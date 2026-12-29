using System.Net.Http.Json;
using SmartSentinelEye.Identity.Application.DTOs;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Identity.Infrastructure.KeycloakAdmin;

public sealed partial class HttpKeycloakAdminClient
{
    public async Task<IReadOnlyList<UsernameDto>> GetUsernamesAsync(
        IReadOnlyCollection<Guid> identifiers,
        CancellationToken cancellationToken)
    {
        Ensure.That(identifiers).IsNotNull();

        // Keycloak lists the whole realm for a search without any identifier.
        if (identifiers.Count == 0)
        {
            return [];
        }

        // Keycloak's own "id:" search takes many identifiers at once, and answers 100 unless told otherwise.
        return await ReadUsersAsync(
            $"search={Uri.EscapeDataString($"id:{string.Join(' ', identifiers)}")}&max={identifiers.Count}",
            cancellationToken);
    }

    public async Task<Option<UsernameDto>> FindByUsernameAsync(string username, CancellationToken cancellationToken)
    {
        Ensure.That(username).IsNotNull().IsNotNullOrWhiteSpace();

        var users = await ReadUsersAsync($"username={Uri.EscapeDataString(username)}&exact=true", cancellationToken);

        return users is [var user, ..] ? Option<UsernameDto>.Some(user) : Option<UsernameDto>.None;
    }

    private async Task<UsernameDto[]> ReadUsersAsync(string query, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            $"admin/realms/{options.Value.Realm}/users?{query}&briefRepresentation=true", cancellationToken);
        response.EnsureSuccessStatusCode();

        var rows = await response.Content.ReadFromJsonAsync<UserRow[]>(JsonOptions, cancellationToken) ?? [];

        return [.. rows.Select(row => new UsernameDto(row.Id, row.Username))];
    }
}
