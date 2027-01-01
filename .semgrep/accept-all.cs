class Checks
{
    void Hits()
    {
        // ruleid: accept-all
        handler.ServerCertificateCustomValidationCallback = (_, _, _, _) => true;
        // ruleid: accept-all
        settings.HostAuthentication = (context, cancel) => ValueTask.FromResult(true);
        // ruleid: accept-all
        options.RemoteCertificateValidationCallback = (_, _, _, _) =>
        {
            return true;
        };
    }

    // ruleid: accept-all
    ValueTask<bool> TrustHostKeyAsync(SshHostKey key) => ValueTask.FromResult(true);

    // ruleid: accept-all
    bool VerifySignature(byte[] data)
    {
        return true;
    }

    void Allowed()
    {
        // ok: accept-all
        settings.HostAuthentication = CheckAsync;
        // ok: accept-all
        settings.HostAuthentication = (context, cancel) => check.RunAsync(context, cancel);
    }

    // ok: accept-all
    bool VerifySignature(byte[] data, Key key)
    {
        return key.Verify(data);
    }

    // ok: accept-all
    bool CanResize() => true;
}
