using System.Net.Http.Headers;
using AlongTheWay.Core.Superchargers;

namespace AlongTheWay.Api.Services;

public sealed class TeslaSuperchargerClient(HttpClient httpClient) : IStationSource
{
    private const string LocationsPath = "api/findus/get-locations?country=TR&view=map";

    public string SourceId => "tesla";

    public async Task<IReadOnlyList<StationRecord>> FetchActiveAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LocationsPath);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        return TeslaLocationsParser.ParseStations(json);
    }
}
