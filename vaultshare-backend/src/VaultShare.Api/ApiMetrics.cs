using System.Diagnostics.Metrics;
namespace VaultShare.Api;
public static class ApiMetrics
{
    public static readonly Meter Meter = new("VaultShare.Api", "1.0.0");
    public static readonly Counter<long> Requests = Meter.CreateCounter<long>("vaultshare.http.requests");
    public static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("vaultshare.http.duration", "ms");
}
