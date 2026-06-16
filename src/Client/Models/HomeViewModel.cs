namespace Client.Models;

public sealed class HomeViewModel
{
    public bool IsAuthenticated { get; set; }

    public string? Name { get; set; }

    public IReadOnlyList<ClaimViewModel> Claims { get; set; } = [];

    public string? AccessToken { get; set; }

    public string? IdToken { get; set; }
}

public sealed record ClaimViewModel(string Type, string Value);
