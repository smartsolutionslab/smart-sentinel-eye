using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.SystemVariables;

namespace SmartSentinelEye.Integration.Tests.Fixtures;

/// <summary>
/// Sends a mutating system-variable request with the <c>If-Match</c>
/// precondition the API requires (ADR-0113 Layer 1). Mirrors
/// <see cref="LayoutRequests"/> and <see cref="OverlayRequests"/>.
///
/// <para>
/// Reads the current version first, so a test that is not about staleness
/// does not track versions by hand. A test that *is* about staleness must
/// send its own version — these helpers always send the current one, so they
/// can never provoke a 409.
/// </para>
/// </summary>
internal static class VariableRequests
{
    /// <summary>A variable name unique enough not to collide across tests or runs.</summary>
    internal static string UniqueName() => $"v{Guid.NewGuid():N}"[..12];

    /// <summary>
    /// Sends the definition and returns the response unchecked: the copies this replaces check
    /// it in different ways, so each call site asserts the outcome it is about.
    /// </summary>
    internal static Task<HttpResponseMessage> DefineAsync(
        HttpClient client,
        DefineVariableBody body,
        string path,
        CancellationToken cancellationToken) =>
        client.PostAsJsonAsync(path, body, cancellationToken);

    internal static async Task<int> VersionAsync(HttpClient variables, string name)
    {
        var fetched = await variables.GetAsync($"/system-variables/{name}");
        fetched.EnsureSuccessStatusCode();
        var payload = await fetched.Content.ReadFromJsonAsync<JsonElement>();

        return payload.GetProperty("version").GetInt32();
    }

    internal static HttpRequestMessage Conditional(HttpMethod method, string name, string relativeUrl, int version)
    {
        var url = relativeUrl.Length == 0
            ? $"/system-variables/{name}"
            : $"/system-variables/{name}/{relativeUrl}";
        HttpRequestMessage request = new(method, url);
        request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");

        return request;
    }

    internal static async Task<HttpResponseMessage> SetValueAsync(HttpClient variables, string name, string value)
    {
        var request = Conditional(
            HttpMethod.Put, name, "value", await VersionAsync(variables, name));
        request.Content = JsonContent.Create(new SetVariableValueBodyBuilder().WithValue(value).Build());

        return await variables.SendAsync(request);
    }

    internal static async Task<HttpResponseMessage> ArchiveAsync(HttpClient variables, string name)
    {
        return await variables.SendAsync(
            Conditional(HttpMethod.Post, name, "archive", await VersionAsync(variables, name)));
    }

    /// <summary>
    /// Archives every one of <paramref name="names"/>, and answers how many it
    /// archived (#2004).
    ///
    /// <para>
    /// <b>Two requests per variable, not one.</b> Archiving carries an
    /// <c>If-Match</c> (ADR-0113), and a caller that drove a variable to an
    /// unknown version — a measurement run whose last write may or may not have
    /// landed — cannot supply it from memory. Reading first costs a round trip
    /// and removes a whole class of 409 that would leave residue behind while
    /// reporting success.
    /// </para>
    ///
    /// <para>
    /// <b>Nothing is swallowed.</b> A failure to archive throws, because the
    /// caller asked for these variables to be gone and a silent partial sweep is
    /// how the residue accumulated in the first place.
    /// </para>
    /// </summary>
    internal static async Task<int> ArchiveAllAsync(
        HttpClient variables, IReadOnlyList<string> names, CancellationToken cancellationToken)
    {
        var archived = 0;
        foreach (var name in names)
        {
            var fetched = await variables.GetAsync($"/system-variables/{name}", cancellationToken);
            fetched.EnsureSuccessStatusCode();
            var payload = await fetched.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);

            using var request =
                Conditional(HttpMethod.Post, name, "archive", payload.GetProperty("version").GetInt32());
            using var response = await variables.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();

            archived++;
        }

        return archived;
    }
}
