#!/usr/bin/env bash
set -euo pipefail
umask 077

version=0.29.9
lab="${XDG_DATA_HOME:-$HOME/.local/share}/headscale-gui-lab"
binary="$lab/bin/headscale"
config="$lab/config.yaml"

install_lab() (
    local arch hash file download
    case "$(uname -m)" in
        x86_64) arch=amd64; hash=b40becb5d94675a05fa7ec11a5ccd0c5c92ecaf03aee80afd3b0c05ef1cfe746 ;;
        aarch64|arm64) arch=arm64; hash=06a6bd3a64847786bac16c1ee27a9fbd77e9bdeae2341c53b076e32acf30cea9 ;;
        *) echo "Arquitetura Linux sem binário disponível para este laboratório." >&2; exit 1 ;;
    esac

    mkdir -p "$lab/bin"
    file="headscale_${version}_linux_$arch"
    if [[ ! -x "$binary" ]]; then
        download="$(mktemp "$lab/$file.XXXXXX")"
        trap 'rm -f -- "$download"' EXIT
        curl --fail --silent --show-error --location --retry 2 \
            "https://github.com/juanfont/headscale/releases/download/v$version/$file" --output "$download"
        printf '%s  %s\n' "$hash" "$download" | sha256sum --check --status
        install -m 0700 "$download" "$binary"
        rm -f -- "$download"
        trap - EXIT
    else
        printf '%s  %s\n' "$hash" "$binary" | sha256sum --check --status
    fi

    if [[ ! -e "$config" ]]; then
        # Generate relative paths resolved from the Linux lab working directory.
        cat > "$config" <<'YAML'
server_url: http://127.0.0.1:8080
listen_addr: 127.0.0.1:8080
metrics_listen_addr: 127.0.0.1:9090
grpc_listen_addr: 127.0.0.1:50443
unix_socket: ./headscale.sock
unix_socket_permission: "0700"
noise:
  private_key_path: ./noise_private.key
prefixes:
  v4: 100.64.0.0/10
  v6: fd7a:115c:a1e0::/48
derp:
  urls:
    - https://controlplane.tailscale.com/derpmap/default
  auto_update_enabled: true
  update_frequency: 24h
database:
  type: sqlite
  sqlite:
    path: ./db.sqlite
policy:
  mode: database
dns:
  magic_dns: true
  base_domain: lab.headscale.test
  override_local_dns: false
YAML
    fi

    cd "$lab"
    "$binary" --config "$config" configtest
    "$binary" version
)

run_headscale() {
    if [[ ! -x "$binary" || ! -f "$config" ]]; then
        echo "Execute install primeiro." >&2
        exit 1
    fi
    cd "$lab"
    exec "$binary" --config "$config" "$@"
}

case "${1:-}" in
    install) install_lab ;;
    serve) run_headscale serve ;;
    init)
        cd "$lab"
        if "$binary" --config "$config" policy get >/dev/null 2>&1; then
            echo 'O laboratório já tem uma política.'
            exit 0
        fi
        if [[ ! -f policy.initial.hujson ]]; then printf '{ "acls": [] }\n' > policy.initial.hujson; fi
        run_headscale policy set --file "$lab/policy.initial.hujson"
        ;;
    api-key) run_headscale apikeys create --expiration 24h ;;
    *) echo "Uso: bash scripts/headscale-wsl.sh {install|serve|init|api-key}" >&2; exit 2 ;;
esac
