namespace QPortico.Ssh.Client.Channels;

/// <summary>Takes a request of the host about a channel. Called by the receive flow.</summary>
/// <param name="type">Its name.</param>
/// <param name="data">What follows the name.</param>
internal delegate void HostRequest(string type, ReadOnlySpan<byte> data);
