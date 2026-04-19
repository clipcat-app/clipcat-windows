namespace Clipcat.Models;

public sealed class PairingPayload
{
    public required string Ip { get; init; }
    public required int Port { get; init; }
    public required string Key { get; init; }
}
