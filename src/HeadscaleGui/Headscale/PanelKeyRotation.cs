namespace HeadscaleGui.Headscale;

public sealed record PanelKeyStatus(string? Prefix, DateTimeOffset? Expiration, string? Problem)
{
    public bool HasAlert => Problem is not null || Expiration is { } expiry
        && expiry <= DateTimeOffset.UtcNow.AddDays(14);
}

public sealed class PanelKeyRotation(HeadscaleClient api, PanelCredential credential)
{
    public event Action? Changed;

    public async Task<PanelKeyStatus> Status()
    {
        if (api.Demo)
            return new("demonstração", DateTimeOffset.UtcNow.AddDays(10), null);
        if (!api.Configured)
            return new(null, null, "Configure a chave administrativa do Headscale no backend.");

        try
        {
            var key = await Current();
            return new(key.Prefix, key.Expiration, null);
        }
        catch (HeadscaleException error)
        {
            return new(null, null, error.Message);
        }
    }

    public async Task<string?> Rotate(string expectedPrefix)
    {
        if (api.Demo || !credential.CanPersist)
            throw new HeadscaleException("Esta instalação precisa de um armazenamento gravável para renovar pelo painel.");
        if (!await credential.RotationLock.WaitAsync(0))
            throw new HeadscaleException("Já existe uma renovação em andamento.");

        try
        {
            var oldValue = credential.Value ?? throw new HeadscaleException("A chave atual está indisponível.");
            var oldKey = await Current();
            if (oldKey.Prefix != expectedPrefix)
                throw new HeadscaleException("A chave já mudou. Atualize a seção Segurança.");

            var replacement = await api.CreateApiKey(DateTimeOffset.UtcNow.AddDays(90));
            try
            {
                await api.VerifyApiKey(replacement);
            }
            catch (HeadscaleException)
            {
                var discarded = await TryExpireReplacement(replacement);
                throw new HeadscaleException(discarded
                    ? "Não foi possível validar a nova chave. A chave anterior continua em uso."
                    : "Não foi possível validar a nova chave. A chave anterior continua em uso. Confira as chaves recém-criadas.");
            }

            var write = await credential.Persist(oldValue, replacement);
            if (write == CredentialWrite.Rejected)
            {
                var discarded = await TryExpireReplacement(replacement);
                throw new HeadscaleException(discarded
                    ? "O armazenamento recusou a alteração. A chave anterior continua em uso."
                    : "O armazenamento recusou a alteração. A chave anterior continua em uso. Confira as chaves recém-criadas.");
            }
            if (write == CredentialWrite.Unconfirmed)
                throw new HeadscaleException("Não foi possível confirmar a gravação. Confira a chave no Infisical antes de tentar novamente. A chave anterior continua válida.");

            credential.Activate(replacement);
            try
            {
                await api.ExpireApiKey(oldKey.Id);
                return null;
            }
            catch (HeadscaleException)
            {
                return "A nova chave já está em uso. Não foi possível revogar a chave anterior. Confira a lista de chaves.";
            }
        }
        finally
        {
            credential.RotationLock.Release();
        }
    }

    public void NotifyChanged() => Changed?.Invoke();

    private async Task<ApiKey> Current() =>
        (await api.ApiKeys()).FirstOrDefault(key => api.IsPanelKey(key.Prefix))
        ?? throw new HeadscaleException("A chave em uso não apareceu na lista do Headscale.");

    private async Task<bool> TryExpireReplacement(string replacement)
    {
        try
        {
            var key = (await api.ApiKeys()).FirstOrDefault(key => HeadscaleClient.MatchesApiKey(replacement, key.Prefix));
            if (key is null)
                return false;
            await api.ExpireApiKey(key.Id);
            return true;
        }
        catch (HeadscaleException)
        {
            return false;
        }
    }
}
