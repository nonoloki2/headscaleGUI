"""Tests for the Infisical provisioning, against a fake Infisical (no network)."""

import base64
import io
import json
import unittest
from unittest import mock
from urllib.error import HTTPError

import infisical


def fake_jwt(identity_id):
    payload = base64.urlsafe_b64encode(json.dumps({"identityId": identity_id}).encode()).decode().rstrip("=")
    return f"aaa.{payload}.bbb"


class FakeInfisical:
    def __init__(self, existing_folders=(), deny=(), plan_blocks_roles=False):
        self.plan_blocks_roles = plan_blocks_roles
        self.calls = []
        self.folders = set(existing_folders)
        self.deny = set(deny)

    def __call__(self, client, url, *, data=None, token=None, method=None):
        path = url.split("infisical.test", 1)[1]
        method = method or ("POST" if data is not None else "GET")
        self.calls.append((method, path.split("?")[0], data, token))
        route = (method, path.split("?")[0])
        if self.plan_blocks_roles and route[1].endswith("/roles"):
            raise HTTPError(url, 400, "bad", {}, io.BytesIO(b'{"message":"Failed to create custom role due to plan RBAC restriction. Upgrade to Infisical Enterprise plan"}'))
        if route[1] in self.deny:
            raise HTTPError(url, 403, "denied", {}, io.BytesIO(b'{"message":"sem permissao"}'))
        if route == ("POST", "/api/v1/auth/universal-auth/login"):
            return {"accessToken": fake_jwt("caller-id")}
        if route == ("POST", "/api/v1/projects"):
            return {"project": {"id": "proj-1", "orgId": "org-1", "environments": [{"slug": "dev"}, {"slug": "prod"}]}}
        if route[0] == "GET" and route[1] == "/api/v2/folders":
            parent = path.split("path=")[1].replace("%2F", "/")
            return {"folders": [{"name": f.rsplit("/", 1)[1]} for f in self.folders if f.rsplit("/", 1)[0] in (parent, "") and parent == (f.rsplit("/", 1)[0] or "/")]}
        if route == ("POST", "/api/v2/folders"):
            self.folders.add(data["path"].rstrip("/") + "/" + data["name"])
            return {"folder": {}}
        if route == ("POST", "/api/v1/identities"):
            return {"identity": {"id": "ident-1"}}
        if route == ("POST", "/api/v1/auth/universal-auth/identities/ident-1"):
            return {"identityUniversalAuth": {"clientId": "panel-client"}}
        if route == ("POST", "/api/v1/auth/universal-auth/identities/ident-1/client-secrets"):
            return {"clientSecret": "panel-secret"}
        if route == ("DELETE", "/api/v1/identities/ident-1"):
            return {}
        if route[1].endswith("/roles") or "/memberships/identities/" in route[1] or route[1].endswith("/environments"):
            return {}
        raise AssertionError(f"unexpected call {route}")


def spec(**changes):
    values = {"url": "https://infisical.test", "projectId": "", "projectName": "Headscale", "environment": "prod",
              "secretPath": "/headscale/painel", "secretName": "HEADSCALE_API_KEY", "dedicated": "1", "organizationId": "",
              "clientId": "admin-client", "clientSecret": "admin-secret"}
    values.update(changes)
    return [values[field] for field in infisical.PROVISION_FIELDS]


class ProvisionTests(unittest.TestCase):
    def run_provision(self, fake, **changes):
        with mock.patch.object(infisical, "request_json", fake), mock.patch.object(infisical, "build_opener"):
            return infisical.provision(spec(**changes))

    def test_new_project_creates_everything_and_returns_the_restricted_identity(self):
        fake = FakeInfisical()
        profile = self.run_provision(fake)

        self.assertEqual(profile["projectId"], "proj-1")
        self.assertEqual((profile["clientId"], profile["clientSecret"]), ("panel-client", "panel-secret"))
        self.assertEqual(fake.folders, {"/headscale", "/headscale/painel"})
        role = next(d for m, p, d, t in fake.calls if p.endswith("/roles"))
        condition = role["permissions"][0]["conditions"]
        self.assertEqual(condition, {"environment": "prod", "secretPath": {"$eq": "/headscale/painel"}})
        self.assertNotIn("delete", role["permissions"][0]["action"])
        self.assertNotIn("read", role["permissions"][0]["action"])  # legacy action, refused by Infisical together with readValue
        self.assertTrue(any("/memberships/identities/caller-id" in p for m, p, d, t in fake.calls))

    def test_the_installer_identity_is_never_returned_when_a_dedicated_one_is_made(self):
        profile = self.run_provision(FakeInfisical())
        self.assertNotIn("admin-secret", json.dumps(profile))

    def test_without_dedicated_identity_the_given_credentials_are_kept(self):
        profile = self.run_provision(FakeInfisical(), dedicated="0")
        self.assertEqual((profile["clientId"], profile["clientSecret"]), ("admin-client", "admin-secret"))

    def test_existing_project_and_folder_are_reused_and_nothing_is_created_twice(self):
        fake = FakeInfisical(existing_folders=["/headscale", "/headscale/painel"])
        self.run_provision(fake, projectId="proj-9", organizationId="org-9")
        self.assertFalse(any(m == "POST" and p == "/api/v1/projects" for m, p, d, t in fake.calls))
        self.assertFalse(any(m == "POST" and p == "/api/v2/folders" for m, p, d, t in fake.calls))

    def test_unknown_environment_is_created_in_a_new_project(self):
        fake = FakeInfisical()
        self.run_provision(fake, environment="homolog")
        env = next(d for m, p, d, t in fake.calls if p.endswith("/environments"))
        self.assertEqual(env, {"name": "homolog", "slug": "homolog"})

    def test_a_refusal_names_the_step_and_does_not_leak_secrets(self):
        with self.assertRaises(infisical.VaultError) as raised:
            self.run_provision(FakeInfisical(deny=["/api/v1/projects"]))
        self.assertIn("criar o projeto", str(raised.exception))
        self.assertNotIn("admin-secret", str(raised.exception))

    def test_dedicated_identity_for_existing_project_needs_the_organization(self):
        with self.assertRaises(infisical.VaultError):
            self.run_provision(FakeInfisical(existing_folders=["/headscale", "/headscale/painel"]), projectId="proj-9")

    def test_a_half_configured_identity_is_removed_when_a_step_fails(self):
        fake = FakeInfisical(deny=["/api/v1/projects/proj-9/roles"])
        with self.assertRaises(infisical.VaultError):
            self.run_provision(fake, projectId="proj-9", organizationId="org-9")
        self.assertTrue(any(m == "DELETE" and p == "/api/v1/identities/ident-1" for m, p, d, t in fake.calls))

    def test_without_custom_roles_a_new_project_gets_the_member_role(self):
        fake = FakeInfisical(plan_blocks_roles=True)
        profile = self.run_provision(fake)
        membership = next(d for m, p, d, t in fake.calls if "memberships/identities/ident-1" in p)
        self.assertEqual(membership, {"roles": [{"role": "member"}]})
        self.assertEqual(profile["clientId"], "panel-client")

    def test_without_custom_roles_an_existing_project_is_refused_and_cleaned_up(self):
        fake = FakeInfisical(existing_folders=["/headscale", "/headscale/painel"], plan_blocks_roles=True)
        with self.assertRaises(infisical.VaultError) as raised:
            self.run_provision(fake, projectId="proj-9", organizationId="org-9")
        self.assertIn("projeto novo", str(raised.exception))
        self.assertTrue(any(m == "DELETE" for m, p, d, t in fake.calls))

    def test_inputs_are_validated(self):
        with self.assertRaises(infisical.VaultError):
            infisical.provision(spec(secretPath="/a/../b"))
        with self.assertRaises(infisical.VaultError):
            infisical.provision(spec(projectName="", projectId=""))
        with self.assertRaises(infisical.VaultError):
            infisical.provision(spec(url="http://infisical.test"))


if __name__ == "__main__":
    unittest.main()
