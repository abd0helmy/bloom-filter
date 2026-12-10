using IsUsernameTakenBloom.Contracts.Requests;
using IsUsernameTakenBloom.Contracts.Responses;
using IsUsernameTakenBloom.Services;
using Microsoft.AspNetCore.Mvc;

namespace IsUsernameTakenBloom.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class UsernameController(UsernameService service) : ControllerBase
    {
        [HttpGet("check/{username}")]
        public async Task<IActionResult> Check(string username)
        {
            var (isTaken, hitDatabase) = await service.IsTakenAsync(username);

            return Ok(new UsernameAvailabilityResponse(
                username,
                isTaken,
                hitDatabase
            ));
        }

        [HttpPost("register")]
        public async Task<IActionResult> Register(
            RegisterUsernameRequest request)
        {
            bool registered = await service.RegisterAsync(request.Username);

            if (!registered)
                return Conflict(new { message = "Username is already taken." });

            return Created($"/api/username/check/{request.Username}",
                new { message = "Username registered successfully." });
        }
    }
}