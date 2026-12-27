"""Store and load the Headscale administrative key with Infisical Universal Auth."""

import json
import os
import re
import sys
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.parse import quote, urlencode, urlsplit
from urllib.request import HTTPRedirectHandler, ProxyHandler, Request, build_opener


class NoRedirects(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


class VaultError(Exception):
    pass


def request_json(client, url, *, data=None, token=None, method=None):
    headers = {"Accept": "application/json"}
    if token is not None:
        headers["Authorization"] = f"Bearer {token}"
    payload = None
    if data is not None:
        headers["Content-Type"] = "application/json"
        payload = json.dumps(data).encode()
    with client.open(Request(url, data=payload, headers=headers, method=method), timeout=15) as response:
        return json.load(response)


class Infisical:
    def __init__(self, profile):
        self.url = profile["url"].rstrip("/")
        url = urlsplit(self.url)
        if url.scheme != "https" or not url.hostname or url.username is not None or url.password is not None:
            raise VaultError("O Infisical requer uma URL HTTPS sem credenciais embutidas.")
        if url.path or url.query or url.fragment:
            raise VaultError("Informe somente a URL base do Infisical.")
        self.scope = {
            "projectId": profile["projectId"],
            "environment": profile["environment"],
            "secretPath": profile["secretPath"],
            "type": "shared",
        }
        self.secret_url = f"{self.url}/api/v4/secrets/{quote(profile['secretName'], safe='')}"
        self.client = build_opener(ProxyHandler({}), NoRedirects())
        auth = request_json(self.client, f"{self.url}/api/v1/auth/universal-auth/login", data={
            "clientId": profile["clientId"],
            "clientSecret": profile["clientSecret"],
        })
        self.token = auth["accessToken"]
        if not isinstance(self.token, str) or not re.fullmatch(r"[A-Za-z0-9._~-]+", self.token):
            raise VaultError("O Infisical não retornou um token válido.")

    def read(self):
        query = urlencode({
            **self.scope,
            "viewSecretValue": "true",
            "includeImports": "false",
            "expandSecretReferences": "false",
        })
        secret = request_json(self.client, f"{self.secret_url}?{query}", token=self.token)["secret"]
        if secret.get("secretValueHidden"):
            raise VaultError("A identidade não pode ler o valor do segredo.")
        return validate_key(secret["secretValue"])

    def create(self, value):
        try:
            result = request_json(self.client, self.secret_url, token=self.token,
                                  data={**self.scope, "secretValue": validate_key(value)})
        except HTTPError as error:
            if error.code in (400, 409):
                raise VaultError("O segredo não foi criado. Confira a pasta e se o nome já existe.") from None
            raise
        if not result.get("secret", {}).get("id"):
            raise VaultError("O Infisical não confirmou a criação do segredo.")
        if self.read() != value:
            raise VaultError("O valor lido do Infisical diverge da chave enviada.")


def replace(vault, expected, replacement):
    try:
        if vault.read() != validate_key(expected):
            return 2
    except (HTTPError, URLError, TimeoutError, VaultError, KeyError, ValueError):
        return 2

    try:
        request_json(vault.client, vault.secret_url, token=vault.token, method="PATCH",
                     data={**vault.scope, "secretValue": validate_key(replacement)})
    except HTTPError as error:
        if error.code in (401, 403, 404, 409, 422):
            return 2
    except (URLError, TimeoutError, ValueError):
        pass

    # The request may have reached the service even if its response was lost.
    # Neither key should be revoked unless the stored value is confirmed.
    return 0 if vault.read() == replacement else 3


def validate_key(value):
    if not isinstance(value, str) or not re.fullmatch(r"[A-Za-z0-9_.-]{12,160}", value):
        raise VaultError("Formato inválido para a chave de API do Headscale.")
    return value


def main():
    command = sys.argv[1]
    if command == "profile":
        fields = ["url", "projectId", "environment", "secretPath", "secretName"]
        profile = dict(zip(fields, sys.argv[2:], strict=True))
        profile["clientId"], profile["clientSecret"] = sys.stdin.read().splitlines()
        json.dump(profile, sys.stdout)
        return

    profile = json.loads(Path(sys.argv[2]).read_text(encoding="utf-8"))
    if command == "replace":
        try:
            vault = Infisical(profile)
        except (HTTPError, URLError, TimeoutError, VaultError, KeyError, ValueError):
            return 2
        expected, replacement = json.load(sys.stdin)
        return replace(vault, expected, replacement)

    vault = Infisical(profile)
    if command == "read":
        print(vault.read())
    elif command == "create":
        vault.create(sys.stdin.read())
    elif command == "launch":
        os.environ["HEADSCALE__API_KEY"] = vault.read()
        os.execv("/usr/bin/dotnet", ["/usr/bin/dotnet", "/opt/headscale-gui/HeadscaleGui.dll"])
    elif command != "check":
        raise VaultError("Opção de integração desconhecida.")


if __name__ == "__main__":
    try:
        sys.exit(main())
    except HTTPError as error:
        sys.exit(f"Infisical recusou a operação (HTTP {error.code}). Confira as permissões e a localização do segredo.")
    except (URLError, TimeoutError):
        sys.exit("Não foi possível conectar ao Infisical por HTTPS.")
    except VaultError as error:
        sys.exit(str(error))
    except (KeyError, TypeError, ValueError, OSError):
        sys.exit("Configuração do Infisical inválida ou resposta incompatível.")
