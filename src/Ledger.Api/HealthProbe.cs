namespace Ledger.Api;

/// <summary>Tiny HTTP client used as a container health check.</summary>
internal static class HealthProbe
{
    public static async Task<int> RunAsync(string ports)
    {
        var port = ports.Split(';', ',')[0].Trim();
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        try
        {
            using var response = await http.GetAsync(new Uri($"http://127.0.0.1:{port}/health"));
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (HttpRequestException)
        {
            return 1;
        }
        catch (TaskCanceledException)
        {
            return 1;
        }
    }
}
