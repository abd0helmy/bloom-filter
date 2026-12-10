# IsUsernameTakenBloom

A high-performance username availability and registration REST API built with **.NET 10**, **PostgreSQL 16**, and a **custom thread-safe in-memory Bloom Filter** that eliminates unnecessary database lookups for available usernames.

---

## Overview

Checking whether a username is taken on every keystroke or registration attempt can put heavy read pressure on the primary database. **IsUsernameTakenBloom** places an in-memory Bloom Filter in front of PostgreSQL:

- If the Bloom Filter says a username is **not present**, it is **guaranteed** to be available—the API returns immediately with `isTaken: false` and `hitDatabase: false` without querying PostgreSQL.
- If the Bloom Filter says a username **might be present**, the API verifies against PostgreSQL (`hitDatabase: true`) to rule out false positives.

---

## How It Works

### Startup Sequence
1. Applies any pending Entity Framework Core migrations (`db.Database.MigrateAsync()`).
2. Loads all existing usernames from PostgreSQL into the singleton `BloomFilter` (`usernameService.InitializeAsync()`).

### Check Flow (`GET /api/username/check/{username}`)
1. Normalizes `username` using `ToLowerInvariant()`.
2. Queries `BloomFilter.MightContain(username)`.
3. If `false`, returns `200 OK` immediately (`isTaken: false`, `hitDatabase: false`).
4. If `true`, checks PostgreSQL via `UsernameRepository.ExistsAsync(username)` and returns `200 OK` with `hitDatabase: true`.

### Registration Flow (`POST /api/username/register`)
1. Validates the request body (`Username` is required, 3–100 characters).
2. Runs the availability check (`IsTakenAsync`); returns `409 Conflict` if already taken.
3. Inserts the normalized username into PostgreSQL (`usernames` table with unique index `IX_usernames_Value`).
   - Concurrent duplicate-insert race conditions are caught via PostgreSQL error code `23505` (`PostgresErrorCodes.UniqueViolation`), updating the Bloom Filter and returning `409 Conflict` cleanly.
4. Adds the newly registered username to the `BloomFilter` and returns `201 Created`.

```mermaid
flowchart TD
    A["Client Request: GET /api/username/check/{username}"] --> B["Normalize username (lowercase)"]
    B --> C{"BloomFilter.MightContain?"}
    C -- No --> D["Return 200 OK (isTaken: false, hitDatabase: false)"]
    C -- Yes --> E["Query PostgreSQL (ExistsAsync)"]
    E --> F["Return 200 OK (isTaken: true/false, hitDatabase: true)"]
```

---

## Bloom Filter Deep Dive

Located in [`Filters/`](IsUsernameTakenBloom/Filters/), the Bloom Filter is implemented from scratch with zero third-party Bloom libraries.

### 1. How a Bloom Filter Works (Zero False Negatives vs. Possible False Positives)

A Bloom Filter is a space-efficient probabilistic data structure backed by a bit array of size $m$, initially filled with all `0`s:

- **Adding an item (`Add`)**: The username is normalized to lowercase, passed through $k$ hash functions to produce $k$ bit indices in $[0, m - 1]$, and each of those bits is set to `1`.
- **Checking an item (`MightContain`)**: The username is passed through the exact same $k$ hash functions, and the bits at those $k$ indices are inspected:
  - **Any bit is `0` → Definitely NOT present (Zero False Negatives)**: If the username had ever been added, all $k$ of its bits would have been flipped to `1` (and bits are never cleared). Returning `false` guarantees 100% accuracy without touching PostgreSQL.
  - **All bits are `1` → Might be present (Possible False Positive)**: Other usernames can collide and set those same $k$ bits to `1` over time. Because a `true` result is probabilistic, the API falls back to PostgreSQL (`ExistsAsync`) to verify whether the username is actually taken.

#### Memory Footprint Examples

| Scenario | Expected Items ($n$) | Target False Positive Rate ($p$) | Bit Array Size ($m$) | Memory Required | Hash Functions ($k$) |
| --- | --- | --- | --- | --- | --- |
| **Default Config** (`appsettings.json`) | `100,000` | `1%` (`0.01`) | `958,519` bits *(next prime above `958,506`)* | **~117 KB** | `7` |
| **Large Scale Example** | `10,000,000` | `1%` (`0.01`) | `~95.9M` bits | **~11.4 MB** | `7` |

*(Default values are configured via `BloomFilterOptions`: `ExpectedItems = 100000`, `FalsePositiveProbability = 0.01`.)*

---

### 2. Optimal Bloom Filter Parameters (`BloomFilterCalculator`)

Rather than guessing the bit array size or hash count, [`BloomFilterCalculator.cs`](IsUsernameTakenBloom/Filters/BloomFilterCalculator.cs) computes them from the standard **Optimal Bloom Filter Parameters** formulas given expected items ($n$) and desired false positive probability ($p$):

$$m = \left\lceil -\frac{n \cdot \ln(p)}{(\ln 2)^2} \right\rceil$$

$$k = \max\left(1,\ \text{round}\left(\frac{m}{n} \cdot \ln 2\right)\right)$$

#### Why round $m$ up to the next prime?
`CalculateBitArraySize` passes the computed $m$ through `NextPrime(...)`. Using a **prime** bit array size guarantees that the double-hashing stride $b$ (where $1 \le b < m$) is always coprime with $m$ ($\gcd(b, m) = 1$). This prevents short wrap-around cycles when stepping by $i \cdot b \pmod m$ and ensures probes distribute evenly across the entire bit array.

---

### 3. Why `XxHash3` Instead of Cryptographic Hashes (`SHA-256`)

Cryptographic hashes such as `SHA-256` are designed for adversarial security properties (preimage and collision resistance), which are unnecessary for an in-memory Bloom Filter and carry significant CPU overhead.

This project uses `System.IO.Hashing.XxHash3` instead because:
- **Speed**: `XxHash3` is a modern, SIMD-accelerated non-cryptographic hash function built for high-throughput hashing of short and long inputs alike.
- **Uniform Distribution**: It provides strong avalanche behavior so similar usernames (e.g., `user1`, `user2`) scatter across unrelated bit positions.
- **Zero Heap Allocation**: `XxHash3.HashToUInt64(ReadOnlySpan<byte>)` returns a 64-bit `ulong` directly on the stack, unlike APIs such as `SHA256.HashData` that allocate a `byte[]` on the managed heap unless given a pre-allocated buffer.

---

### 4. Zero-Allocation UTF-8 Encoding with `stackalloc`

Calling `Encoding.UTF8.GetBytes(string)` allocates a new `byte[]` on the managed heap on every single request, creating unnecessary GC pressure under high check traffic.

In `BloomFilter.GetHashes` ([`BloomFilter.cs`](IsUsernameTakenBloom/Filters/BloomFilter.cs)), UTF-8 encoding happens directly on the stack for typical usernames:

```csharp
string normalized = item.ToLowerInvariant();
int maxBytes = Encoding.UTF8.GetMaxByteCount(normalized.Length);

Span<byte> buffer = maxBytes <= 256
    ? stackalloc byte[256]
    : new byte[maxBytes];

int len = Encoding.UTF8.GetBytes(normalized, buffer);
ulong hash = XxHash3.HashToUInt64(buffer[..len]);
```

- Because valid usernames are capped at 100 characters, `maxBytes <= 256` holds in normal API traffic, keeping the UTF-8 buffer on the stack with **zero heap allocations**.
- A heap fallback (`new byte[maxBytes]`) guards against stack overflow if a caller passes an unexpectedly long string directly to `BloomFilter`.

---

### 5. Generating $k$ Hashes from One Hash via Double Hashing

Computing $k$ independent hash functions (e.g., 7 separate hashes) per lookup is wasteful. Instead, [`BloomFilter.cs`](IsUsernameTakenBloom/Filters/BloomFilter.cs) uses the **Kirsch–Mitzenmacher double-hashing technique** to derive all $k$ indices from a **single** 64-bit `XxHash3` call:

$$h_i(x) = (a + i \cdot b) \bmod m \qquad \text{for } i = 0, 1, \dots, k - 1$$

1. Split the 64-bit hash into two 32-bit components:
   - `a = (uint)hash % _bitArraySize` (lower 32 bits)
   - `b = (hash >> 32) % _bitArraySize` (upper 32 bits)
2. Guard against a zero stride (`if (b == 0) b = 1;`) so all $k$ iterations do not collapse onto the same bit index `a`.

---

### 6. Lock-Free Thread Safety & Race Conditions (`Interlocked.Or` & `Volatile.Read`)

`BloomFilter` is registered as a **Singleton** (`AddSingleton<BloomFilter>()`), meaning multiple concurrent HTTP requests read and mutate the same `_bitArray` simultaneously.

Bits are packed 64 per `ulong` inside `ulong[] _bitArray` (`arrayIndex = index / 64`, `bitPosition = index % 64`, `mask = 1UL << bitPosition`):

- **Lock-free Writes (`Interlocked.Or`)**:
  A naive `_bitArray[arrayIndex] |= mask` is a non-atomic read-modify-write. Two threads setting *different* bits inside the same 64-bit `ulong` could read the same old value and overwrite each other's bit (a lost update). `Interlocked.Or(ref _bitArray[arrayIndex], mask)` executes an atomic CPU-level bitwise OR—preserving all concurrent bit updates without a global `lock`.
- **Consistent Reads (`Volatile.Read`)**:
  `Volatile.Read(ref _bitArray[arrayIndex])` prevents JIT/CPU register caching or instruction reordering, ensuring reader threads reliably observe bits recently published by writer threads across CPU cores without locking.
- **Database Race Condition Guard**:
  In `UsernameService.RegisterAsync` ([`UsernameService.cs`](IsUsernameTakenBloom/Services/UsernameService.cs)), two concurrent requests trying to register the *same* new username at the exact same moment can both pass `IsTakenAsync` before either commits. PostgreSQL's unique index `IX_usernames_Value` enforces final consistency; catching `DbUpdateException` when `SqlState == PostgresErrorCodes.UniqueViolation` (`23505`) updates the Bloom Filter and returns `409 Conflict` instead of an unhandled `500` error.

---

## Tech Stack

- **Runtime & Framework**: .NET 10 / ASP.NET Core Web API
- **Database & ORM**: PostgreSQL 16, Entity Framework Core (`Npgsql.EntityFrameworkCore.PostgreSQL`)
- **Hashing**: `System.IO.Hashing` (`XxHash3`)
- **API Docs**: Microsoft.AspNetCore.OpenApi + [Scalar](https://scalar.com/) (`/scalar`)
- **Containerization**: Docker & Docker Compose

---

## Project Structure

```text
IsUsernameTakenBloom/
├── IsUsernameTakenBloom.sln
├── .gitignore
├── .dockerignore
├── README.md
└── IsUsernameTakenBloom/
    ├── Contracts/
    │   ├── Requests/
    │   │   └── RegisterUsernameRequest.cs
    │   └── Responses/
    │       └── UsernameAvailabilityResponse.cs
    ├── Controllers/
    │   └── UsernameController.cs
    ├── Filters/
    │   ├── BloomFilter.cs
    │   ├── BloomFilterCalculator.cs
    │   └── BloomFilterOptions.cs
    ├── Migrations/
    ├── Persistence/
    │   ├── AppDbContext.cs
    │   ├── Configurations/
    │   │   └── UsernameConfiguration.cs
    │   ├── Entities/
    │   │   └── Username.cs
    │   └── Repositories/
    │       └── UsernameRepository.cs
    ├── Properties/
    │   └── launchSettings.json
    ├── Services/
    │   └── UsernameService.cs
    ├── docker/
    │   └── compose.yaml
    ├── Dockerfile
    ├── Program.cs
    ├── appsettings.json
    └── appsettings.Development.json
```

---

## Getting Started

### Option 1: Docker Compose (Recommended)

1. **Clone the repository**
   ```bash
   git clone https://github.com/abd0helmy/bloom-filter.git
   cd bloom-filter/IsUsernameTakenBloom/docker
   ```

2. **Create a `.env` file** inside `IsUsernameTakenBloom/docker/`:
   ```env
   POSTGRES_PASSWORD=your_strong_password
   ```

3. **Build and start the services**
   ```bash
   docker compose up -d --build
   ```

4. **Access the services**
   - **API Base URL**: `http://localhost:8081`
   - **Scalar API Reference**: `http://localhost:8081/scalar`
   - **PostgreSQL**: `localhost:5433` (`Database=username_bloom`, `Username=postgres`)

5. **Rebuild only the API container after code changes**
   ```bash
   docker compose up -d --build api
   ```

---

### Option 2: Local Development (.NET 10 SDK)

1. **Start PostgreSQL** (you can run only the DB container from `IsUsernameTakenBloom/docker/`):
   ```bash
   docker compose up -d db
   ```

2. **Configure your connection string** in `IsUsernameTakenBloom/appsettings.Development.json`:
   ```json
   {
     "ConnectionStrings": {
       "DefaultConnection": "Host=localhost;Port=5433;Database=username_bloom;Username=postgres;Password=your_strong_password"
     }
   }
   ```

3. **Run the API** from the repository root:
   ```bash
   dotnet run --project IsUsernameTakenBloom/IsUsernameTakenBloom.csproj
   ```

4. **Access locally**
   - **API Base URL**: `http://localhost:5244`
   - **Scalar API Reference**: `http://localhost:5244/scalar`

---

## API Reference

### Check Username Availability

`GET /api/username/check/{username}`

```bash
curl http://localhost:8081/api/username/check/abdo
```

**Response — Available (Bloom Filter short-circuit, no DB query):**
```json
{
  "username": "abdo",
  "isTaken": false,
  "hitDatabase": false
}
```

**Response — Verified against PostgreSQL (taken, or Bloom Filter false positive):**
```json
{
  "username": "abdo",
  "isTaken": true,
  "hitDatabase": true
}
```

---

### Register Username

`POST /api/username/register`

**Validation rules:** `username` is required and must be between `3` and `100` characters.

```bash
curl -X POST http://localhost:8081/api/username/register \
  -H "Content-Type: application/json" \
  -d '{"username": "abdo"}'
```

**`201 Created`:**
```json
{
  "message": "Username registered successfully."
}
```

**`409 Conflict`:**
```json
{
  "message": "Username is already taken."
}
```

---

## Author

**Abdo Helmy**
- GitHub: [@abd0helmy](https://github.com/abd0helmy)
- LinkedIn: [in/abdohelmy](https://www.linkedin.com/in/abdohelmy/)
