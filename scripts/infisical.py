"""Store and load the Headscale administrative key with Infisical Universal Auth, and provision the vault for it."""

import base64
import json
import os
import re
import secrets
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


def jwt_identity_id(token):
    """Best effort: the Universal Auth access token carries the caller's identity id."""
    try:
        payload = token.split(".")[1]
        payload += "=" * (-len(payload) % 4)
        value = json.loads(base64.urlsafe_b64decode(payload))
    except (IndexError, ValueError):
        return None
    identity = value.get("identityId") if isinstance(value, dict) else None
    return identity if isinstance(identity, str) and re.fullmatch(r"[A-Za-z0-9-]+", identity) else None


class Provisioner:
    """Creates the project, folder and a restricted identity so nobody has to prepare Infisical by hand.

    The installation identity is only used here. It is never written to the server: the panel receives a
    dedicated identity that can only touch one secret folder (or, if the user declines, the same credentials).
    """

    def __init__(self, spec, log=lambda text: print(text, file=sys.stderr)):
        self.spec = spec
        self.log = log
        self.url = spec["url"].rstrip("/")
        url = urlsplit(self.url)
        if url.scheme != "https" or not url.hostname or url.username is not None or url.password is not None or url.path:
            raise VaultError("O Infisical requer uma URL HTTPS base, sem credenciais embutidas.")
        self.client = build_opener(ProxyHandler({}), NoRedirects())
        auth = self.call("entrar com a identidade de instalação", "POST", "/api/v1/auth/universal-auth/login", {
            "clientId": spec["clientId"], "clientSecret": spec["clientSecret"]})
        self.token = auth["accessToken"]
        if not isinstance(self.token, str) or not re.fullmatch(r"[A-Za-z0-9._~-]+", self.token):
            raise VaultError("O Infisical não retornou um token válido.")

    def call(self, step, method, path, data=None):
        try:
            return request_json(self.client, f"{self.url}{path}", data=data, token=getattr(self, "token", None), method=method)
        except HTTPError as error:
            detail = ""
            try:
                detail = str(json.load(error).get("message", ""))[:200]
            except (ValueError, AttributeError, OSError):
                pass
            raise VaultError(f"Infisical recusou a etapa '{step}' (HTTP {error.code}). {detail}".strip()) from None

    def ensure_project(self):
        spec = self.spec
        self.created_project = False
        if spec["projectId"]:
            self.project_id = spec["projectId"]
            self.org_id = spec["organizationId"] or None
            self.log("Projeto existente: usando o informado.")
            return
        slug = re.sub(r"[^a-z0-9-]+", "-", spec["projectName"].lower()).strip("-")[:50] or "headscale"
        slug = f"{slug}-{secrets.token_hex(2)}" if len(slug) < 5 else slug
        project = self.call("criar o projeto", "POST", "/api/v1/projects", {
            "projectName": spec["projectName"], "slug": slug, "type": "secret-manager"})["project"]
        self.project_id = project["id"]
        self.created_project = True
        self.org_id = project.get("orgId")
        self.log(f"Projeto criado: {spec['projectName']} ({self.project_id}).")
        known = {environment.get("slug") for environment in project.get("environments", [])}
        if spec["environment"] not in known:
            self.call("criar o ambiente", "POST", f"/api/v1/projects/{quote(self.project_id)}/environments", {
                "name": spec["environment"], "slug": spec["environment"]})
            self.log(f"Ambiente criado: {spec['environment']}.")
        # The creator may not be a member yet. Adding it as admin is harmless if it already is.
        me = jwt_identity_id(self.token)
        if me:
            try:
                self.call("adicionar a identidade de instalação ao projeto", "POST",
                          f"/api/v1/projects/{quote(self.project_id)}/memberships/identities/{quote(me)}", {"roles": [{"role": "admin"}]})
            except VaultError:
                pass

    def ensure_folders(self):
        parent = "/"
        for name in [part for part in self.spec["secretPath"].split("/") if part]:
            listing = self.call("listar as pastas", "GET", "/api/v2/folders?" + urlencode({
                "projectId": self.project_id, "environment": self.spec["environment"], "path": parent}))
            if name not in {folder.get("name") for folder in listing.get("folders", [])}:
                self.call("criar a pasta", "POST", "/api/v2/folders", {
                    "projectId": self.project_id, "environment": self.spec["environment"], "name": name, "path": parent})
                self.log(f"Pasta criada: {parent.rstrip('/')}/{name}.")
            parent = parent.rstrip("/") + "/" + name

    def create_panel_identity(self):
        if not self.org_id:
            raise VaultError("Informe o ID da organização para criar a identidade exclusiva do painel.")
        tag = secrets.token_hex(3)
        identity = self.call("criar a identidade do painel", "POST", "/api/v1/identities", {
            "name": f"headscale-gui-{tag}", "organizationId": self.org_id})["identity"]["id"]
        try:
            return self.configure_panel_identity(identity, tag)
        except VaultError:
            # Do not leave a half-configured identity behind.
            try:
                self.call("remover a identidade incompleta", "DELETE", f"/api/v1/identities/{quote(identity)}")
            except VaultError:
                pass
            raise

    def configure_panel_identity(self, identity, tag):
        spec = self.spec
        try:
            client_id = self.call("ativar o Universal Auth", "POST", f"/api/v1/auth/universal-auth/identities/{quote(identity)}", {})[
                "identityUniversalAuth"]["clientId"]
        except VaultError:
            # New identities may already come with Universal Auth enabled.
            client_id = self.call("ler o Universal Auth", "GET", f"/api/v1/auth/universal-auth/identities/{quote(identity)}")[
                "identityUniversalAuth"]["clientId"]
        client_secret = self.call("criar o segredo de acesso", "POST", f"/api/v1/auth/universal-auth/identities/{quote(identity)}/client-secrets", {"description": "Painel Headscale", "ttl": 0, "numUsesLimit": 0})["clientSecret"]
        role = f"headscale-gui-{tag}"
        try:
            self.call("criar o papel restrito", "POST", f"/api/v1/projects/{quote(self.project_id)}/roles", {
                "slug": role, "name": "Painel Headscale (somente esta pasta)",
                "description": "Ler, criar e renovar o segredo da chave do painel",
                "permissions": [{"subject": "secrets", "action": ["describeSecret", "readValue", "create", "edit"],
                                 "conditions": {"environment": spec["environment"], "secretPath": {"$eq": spec["secretPath"]}}}]})
            scope = "só lê e renova o segredo desta pasta"
        except VaultError as error:
            # Custom roles are an Enterprise feature. A project we just created is exclusive to the panel,
            # so the built-in member role is safe there. In a shared project it would be too broad.
            if not (self.created_project and "plan" in str(error).lower()):
                raise VaultError("O plano do Infisical não permite papéis restritos e este projeto já existia. "
                                 "Use um projeto novo (deixe o ID em branco) ou prepare a identidade à mão.") from None
            role = "member"
            scope = "é membro de um projeto exclusivo do painel (o plano do Infisical não permite restringir por pasta)"
        self.call("dar acesso ao projeto", "POST", f"/api/v1/projects/{quote(self.project_id)}/memberships/identities/{quote(identity)}",
                  {"roles": [{"role": role}]})
        self.log(f"Identidade exclusiva criada: {scope}.")
        return client_id, client_secret

    def run(self):
        spec = self.spec
        self.ensure_project()
        self.ensure_folders()
        client_id, client_secret = spec["clientId"], spec["clientSecret"]
        if spec["dedicated"]:
            client_id, client_secret = self.create_panel_identity()
        return {"url": self.url, "projectId": self.project_id, "environment": spec["environment"],
                "secretPath": spec["secretPath"], "secretName": spec["secretName"],
                "clientId": client_id, "clientSecret": client_secret}


PROVISION_FIELDS = ["url", "projectId", "projectName", "environment", "secretPath", "secretName",
                    "dedicated", "organizationId", "clientId", "clientSecret"]


def provision(lines):
    values = dict(zip(PROVISION_FIELDS, lines, strict=True))
    values["dedicated"] = values["dedicated"] == "1"
    if not values["projectId"] and not values["projectName"]:
        raise VaultError("Informe o ID de um projeto existente ou o nome de um novo.")
    if not re.fullmatch(r"/([A-Za-z0-9._-]+(/[A-Za-z0-9._-]+)*)?", values["secretPath"]) or any(part in (".", "..") for part in values["secretPath"].split("/")):
        raise VaultError("Pasta do segredo inválida.")
    return Provisioner(values).run()



EMERGENCY_FIELDS = ["url", "projectName", "environment", "clientId", "clientSecret", "user"]


def store_emergency(lines):
    """Puts the emergency administrator's recovery codes in a NEW project the panel identity never receives."""
    values = dict(zip(EMERGENCY_FIELDS, lines[:len(EMERGENCY_FIELDS)], strict=True))
    codes = [line.strip() for line in lines[len(EMERGENCY_FIELDS):] if line.strip()]
    if not codes or not re.fullmatch(r"[A-Za-z0-9._13624 13624-]{3,64}", values["user"]):
        raise VaultError("Códigos ou usuário de emergência inválidos.")
    values.update(projectId="", organizationId="", secretPath="/recuperacao", secretName=values["user"], dedicated=False)
    worker = Provisioner(values)
    worker.ensure_project()
    worker.ensure_folders()
    worker.call("guardar os códigos de recuperação", "POST", f"/api/v4/secrets/{quote(values['user'], safe='')}", {
        "projectId": worker.project_id, "environment": values["environment"], "secretPath": "/recuperacao",
        "type": "shared", "secretValue": "\n".join(codes)})
    return {"projectId": worker.project_id, "secretPath": "/recuperacao", "secretName": values["user"]}


def main():
    command = sys.argv[1]
    if command == "profile":
        fields = ["url", "projectId", "environment", "secretPath", "secretName"]
        profile = dict(zip(fields, sys.argv[2:], strict=True))
        profile["clientId"], profile["clientSecret"] = sys.stdin.read().splitlines()
        json.dump(profile, sys.stdout)
        return

    if command == "emergency":
        json.dump(store_emergency(sys.stdin.read().split("\n")), sys.stdout)
        return

    if command == "provision":
        json.dump(provision(sys.stdin.read().split("\n")[:len(PROVISION_FIELDS)]), sys.stdout)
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
