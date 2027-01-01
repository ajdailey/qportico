using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>A public key is of a type we do not use. It can be a whole one.</summary>
internal sealed class UnknownKeyTypeException(string type)
    : ProtocolException($"The key type {type} is not supported.");
