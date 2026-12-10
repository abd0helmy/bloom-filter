namespace IsUsernameTakenBloom.Contracts.Requests;

using System.ComponentModel.DataAnnotations;

public record RegisterUsernameRequest(
    [Required]
    [StringLength(100, MinimumLength = 3)]
    string Username
);