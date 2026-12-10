namespace IsUsernameTakenBloom.Contracts.Responses;

public record UsernameAvailabilityResponse(
    string Username,
    bool IsTaken,
    bool HitDatabase
);