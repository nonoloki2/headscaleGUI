#!/usr/bin/env bash
set +x
set -euo pipefail
umask 077
version=0.29.9
headscale=/usr/local/bin/headscale
config=/etc/headscale/config.yaml
panel=/opt/headscale-gui
unit=headscale-gui.service
expected_payload=__PAYLOAD_SHA256__

die() { printf 'Erro: %s\n' "$*" >&2; exit 1; }
step() { printf '\n== %s ==\n' "$*"; }
valid_key() { [[ $1 =~ ^[A-Za-z0-9_.-]{12,160}$ ]]; }
unit_exists() { [[ "$(systemctl show "$1" -p LoadState --value)" != not-found ]]; }

work=
generated_prefix=
cleanup() {
    if [[ -n $generated_prefix ]]; then
        headscale_cli apikeys expire --prefix "$generated_prefix" >/dev/null 2>&1 ||
            printf 'Confira a chave criada com prefixo %s. A revogação automática falhou.\n' "$generated_prefix" >&2
    fi
    if [[ -n $work ]]; then rm -rf -- "$work"; fi
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

extract_bundle() {
    local line
    line=$(awk '/^__HEADSCALE_GUI_ARCHIVE_BELOW__$/ {print NR + 1; exit}' "$0")
    [[ -n $line ]] || die 'Marcador do pacote ausente.'
    work=$(mktemp -d)
    tail -n "+$line" "$0" > "$work/payload.tar.gz"
    printf '%s  %s\n' "$expected_payload" "$work/payload.tar.gz" | sha256sum --status -c ||
        die 'O SHA-256 do conteúdo não confere.'
    mkdir "$work/panel"
    tar -xzf "$work/payload.tar.gz" -C "$work/panel"
    [[ -r $work/panel/HeadscaleGui.dll && -r $work/panel/HeadscaleGui.runtimeconfig.json &&
        -r $work/panel/wwwroot/smartdev-logo.jpeg && -r $work/panel/deploy/infisical.py ]] || die 'Pacote incompleto.'
}

check_platform() {
    (( EUID == 0 )) || die "Execute com sudo bash $(basename "$0") --console."
    [[ -t 0 && -d /run/systemd/system ]] ||
        die 'É necessário um terminal interativo num servidor Linux com systemd.'
    detect_package_manager
    case "$(uname -m)" in
        x86_64) arch=amd64; hash=b40becb5d94675a05fa7ec11a5ccd0c5c92ecaf03aee80afd3b0c05ef1cfe746 ;;
        aarch64) arch=arm64; hash=06a6bd3a64847786bac16c1ee27a9fbd77e9bdeae2341c53b076e32acf30cea9 ;;
        *) die 'Arquiteturas suportadas: x86_64 e aarch64.' ;;
    esac
}

# One installer for every distribution: it finds the package manager and installs what is missing,
# the same way the VMware Workstation installer does. Nothing here is tied to a single distro.
detect_package_manager() {
    local name=desconhecida
    if [[ -r /etc/os-release ]]; then name=$(. /etc/os-release && printf '%s' "${PRETTY_NAME:-$ID}"); fi
    if command -v apt-get >/dev/null; then pm=apt
    elif command -v dnf >/dev/null; then pm=dnf
    elif command -v yum >/dev/null; then pm=yum
    elif command -v zypper >/dev/null; then pm=zypper
    elif command -v pacman >/dev/null; then pm=pacman
    else die "Não encontrei um gerenciador de pacotes conhecido (apt, dnf, yum, zypper ou pacman) em $name."
    fi
    printf 'Sistema: %s · pacotes: %s\n' "$name" "$pm"
}

pkg_refresh() {
    case $pm in
        apt) DEBIAN_FRONTEND=noninteractive apt-get update -qq ;;
        zypper) zypper --non-interactive refresh ;;
        pacman) pacman -Sy --noconfirm ;;
        *) : ;;
    esac
}

# Installs packages; the names are the same on every distro except where the case below says otherwise.
pkg_install() {
    case $pm in
        apt) DEBIAN_FRONTEND=noninteractive apt-get install -y "$@" ;;
        dnf) dnf -y install "$@" ;;
        yum) yum -y install "$@" ;;
        zypper) zypper --non-interactive install "$@" ;;
        pacman) pacman -S --noconfirm --needed "$@" ;;
    esac
}

pkg_name() {
    case "$1:$pm" in
        python3:pacman) printf python ;;
        dotnet:pacman) printf aspnet-runtime ;;
        dotnet:*) printf aspnetcore-runtime-10.0 ;;
        icu:apt) printf 'libicu[0-9]*' ;;
        icu:pacman) printf icu ;;
        icu:*) printf libicu ;;
        ssl:apt) printf 'libssl[0-9]*' ;;
        ssl:dnf|ssl:yum) printf openssl-libs ;;
        ssl:zypper) printf libopenssl3 ;;
        ssl:pacman) printf openssl ;;
        *) printf '%s' "$1" ;;
    esac
}

have_aspnet10() { dotnet --list-runtimes 2>/dev/null | grep -q '^Microsoft\.AspNetCore\.App 10\.'; }

ensure_tool() {
    command -v "$1" >/dev/null || pkg_install "$(pkg_name "$1")"
}

ensure_dotnet() {
    if ! have_aspnet10; then
        # 1) The distribution's own package, when it already ships .NET 10.
        pkg_install "$(pkg_name dotnet)" >/dev/null 2>&1 || true
    fi
    if ! have_aspnet10; then
        # 2) Microsoft's official installer, which works on any distribution. It checks the runtime's checksum.
        printf 'O repositório da distribuição não tem o ASP.NET Core 10. Baixando do site oficial da Microsoft.\n'
        pkg_install ca-certificates "$(pkg_name icu)" "$(pkg_name ssl)" >/dev/null 2>&1 || true
        curl --silent --show-error --fail --location --retry 2 https://dot.net/v1/dotnet-install.sh -o "$work/dotnet-install.sh"
        bash "$work/dotnet-install.sh" --runtime aspnetcore --channel 10.0 --install-dir /usr/share/dotnet --no-path
        ln -sf /usr/share/dotnet/dotnet /usr/local/bin/dotnet
    fi
    have_aspnet10 || die 'Não consegui instalar o ASP.NET Core 10. Confira a internet e as bibliotecas ICU e OpenSSL.'
    # The service unit starts /usr/bin/dotnet on every distribution.
    [[ -x /usr/bin/dotnet ]] || ln -s "$(readlink -f "$(command -v dotnet)")" /usr/bin/dotnet
}

check_free_port() {
    if command -v ss >/dev/null && [[ -n $(ss -H -ltn "sport = :$1") ]]; then
        die "A porta TCP $1 já está em uso."
    fi
}

wait_http() {
    local attempt
    for attempt in {1..12}; do
        if curl --silent --fail --noproxy '*' --max-time 3 -o /dev/null "$@"; then return 0; fi
        sleep 1
    done
    return 1
}

verify_api() {
    local status
    # Keep the credential out of curl's process arguments.
    status=$(printf 'header = "Authorization: Bearer %s"\n' "$api_key" |
        curl --disable --config - --silent --show-error --fail --noproxy '*' --max-time 12 \
            -o /dev/null --write-out '%{http_code}' "${api_url%/}/api/v1/user") || return 1
    [[ $status == 200 ]]
}

check_unused() {
    local item
    for item in "$@"; do
        [[ ! -e $item && ! -L $item ]] || die "Já existe $item. Consulte os serviços instalados antes de continuar."
    done
}

prompt_vault() {
    local answer
    read -r -p 'Usar o Infisical para guardar a chave administrativa? [s/N] ' answer
    [[ $answer == [sS] ]] || return 0
    use_vault=1
    read -r -p 'URL HTTPS do Infisical [https://app.infisical.com]: ' vault_url
    vault_url=${vault_url:-https://app.infisical.com}
    vault_url=${vault_url%/}
    [[ $vault_url =~ ^https://[A-Za-z0-9.-]+(:[0-9]{1,5})?$ ]] || die 'Informe a URL HTTPS do Infisical sem caminho.'
    if [[ $mode == 2 ]]; then
        read -r -p 'Usar a chave já cadastrada em um segredo existente? [s/N] ' answer
        if [[ $answer == [sS] ]]; then reuse_vault=1; fi
    fi
    if [[ $reuse_vault == 0 ]]; then
        read -r -p 'Criar o projeto, as pastas e a identidade do painel no Infisical automaticamente? [S/n] ' answer
        [[ $answer == [nN] ]] || vault_auto=1
    fi
    if [[ $vault_auto == 1 ]]; then
        read -r -p 'ID de um projeto existente (vazio = criar um projeto novo): ' vault_project
        if [[ -z $vault_project ]]; then
            read -r -p 'Nome do novo projeto [Headscale]: ' vault_project_name
            vault_project_name=${vault_project_name:-Headscale}
        fi
    else
        read -r -p 'Project ID: ' vault_project
    fi
    read -r -p 'Slug do ambiente [prod]: ' vault_env
    vault_env=${vault_env:-prod}
    if [[ $vault_auto == 1 ]]; then
        read -r -p 'Pasta do segredo (criada se não existir) [/headscale]: ' vault_path
        vault_path=${vault_path:-/headscale}
    else
        read -r -p 'Pasta do segredo [/]: ' vault_path
        vault_path=${vault_path:-/}
    fi
    read -r -p 'Nome do segredo [HEADSCALE_API_KEY]: ' vault_name
    vault_name=${vault_name:-HEADSCALE_API_KEY}
    [[ $vault_env =~ ^[A-Za-z0-9_-]+$ && $vault_path == /* && $vault_name =~ ^[A-Za-z_][A-Za-z0-9_-]*$ &&
        $vault_project =~ ^[A-Za-z0-9-]*$ && $vault_project_name =~ ^([A-Za-z0-9][A-Za-z0-9\ ._-]{0,63})?$ ]] ||
        die 'Localização do segredo inválida.'
    [[ $vault_auto == 1 || -n $vault_project ]] || die 'Informe o Project ID.'
    if [[ $vault_auto == 1 ]]; then
        printf 'A identidade abaixo só é usada agora. Ela precisa poder criar projetos e identidades; não fica gravada no servidor.\n'
        read -r -p 'Client ID da identidade de instalação (Universal Auth): ' vault_id
    else
        read -r -p 'Universal Auth Client ID: ' vault_id
    fi
    read -r -s -p 'Universal Auth Client Secret: ' vault_client_secret
    printf '\n'
    [[ -n $vault_id && -n $vault_client_secret ]] || die 'Universal Auth requer Client ID e Client Secret.'
    if [[ $vault_auto == 1 ]]; then
        read -r -p 'Criar uma identidade exclusiva do painel, com acesso só a esta pasta? [S/n] ' answer
        [[ $answer == [nN] ]] || vault_dedicated=1
        if [[ $vault_dedicated == 1 && -n $vault_project ]]; then
            read -r -p 'ID da organização no Infisical: ' vault_org
            [[ $vault_org =~ ^[A-Za-z0-9-]+$ ]] || die 'Informe o ID da organização.'
        fi
    fi
}

prompt_key() {
    local answer
    [[ $mode == 2 && $reuse_vault == 0 ]] || return 0
    local_headscale=$(command -v headscale || true)
    if [[ -x ${local_headscale:-/usr/local/bin/headscale} && -r $config ]]; then
        local_headscale=${local_headscale:-/usr/local/bin/headscale}
        read -r -p 'Gerar chave pelo Headscale local em /etc/headscale/config.yaml? [s/N] ' answer
        if [[ $answer == [sS] ]]; then
            generate_local=1
            return
        fi
    fi
    read -r -s -p 'Chave de API administrativa: ' api_key
    printf '\n'
    valid_key "$api_key" || die 'Formato de chave inválido.'
}

prepare_vault() {
    local profile="$work/infisical.json"
    if [[ $vault_auto == 1 ]]; then
        # Credentials go through stdin, never through process arguments.
        printf '%s\n' "$vault_url" "$vault_project" "$vault_project_name" "$vault_env" "$vault_path" "$vault_name" \
            "$vault_dedicated" "$vault_org" "$vault_id" "$vault_client_secret" |
            /usr/bin/python3 "$work/panel/deploy/infisical.py" provision > "$profile"
    else
        printf '%s\n%s\n' "$vault_id" "$vault_client_secret" |
            /usr/bin/python3 "$work/panel/deploy/infisical.py" profile \
                "$vault_url" "$vault_project" "$vault_env" "$vault_path" "$vault_name" > "$profile"
    fi
    if [[ $reuse_vault == 1 ]]; then
        api_key=$(/usr/bin/python3 "$work/panel/deploy/infisical.py" read "$profile")
    else
        /usr/bin/python3 "$work/panel/deploy/infisical.py" check "$profile"
    fi
}

# PostgreSQL for the panel's own data (users, audit). The service reaches it through the local Unix socket with peer
# authentication: the system user headscale-gui is the database role, so there is no database password anywhere.
install_database() {
    local fresh=0 attempt
    step 'Instalar e preparar o PostgreSQL do painel'
    if ! unit_exists postgresql.service; then
        case $pm in
            apt|pacman) pkg_install postgresql ;;
            *) pkg_install postgresql-server ;;
        esac
        fresh=1
    fi
    if [[ $fresh == 1 ]]; then
        case $pm in
            dnf|yum) [[ -s /var/lib/pgsql/data/PG_VERSION ]] || postgresql-setup --initdb ;;
            pacman) [[ -s /var/lib/postgres/data/PG_VERSION ]] ||
                runuser -u postgres -- initdb --auth-local=peer --auth-host=reject -D /var/lib/postgres/data ;;
        esac
    fi
    systemctl enable --now postgresql
    for attempt in {1..30}; do
        runuser -u postgres -- psql -qtAc 'select 1' >/dev/null 2>&1 && break
        sleep 1
    done
    runuser -u postgres -- psql -qtAc 'select 1' >/dev/null 2>&1 || die 'O PostgreSQL não respondeu pelo socket local.'
    if [[ $fresh == 1 ]]; then
        # A brand new server needs no network port at all.
        runuser -u postgres -- psql -qc "ALTER SYSTEM SET listen_addresses = ''"
        systemctl restart postgresql
        for attempt in {1..30}; do
            runuser -u postgres -- psql -qtAc 'select 1' >/dev/null 2>&1 && break
            sleep 1
        done
    fi
    # Peer authentication only works if local connections are not simply trusted.
    if [[ $(runuser -u postgres -- psql -qtAc "select count(*) from pg_hba_file_rules where type = 'local' and auth_method = 'trust'") != 0 ]]; then
        die 'O PostgreSQL deste servidor aceita conexões locais sem autenticação (trust). Troque por peer em pg_hba.conf e rode de novo.'
    fi
    runuser -u postgres -- psql -v ON_ERROR_STOP=1 -q <<'SQL'
DO $$ BEGIN
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'headscale-gui') THEN CREATE ROLE "headscale-gui" LOGIN; END IF;
END $$;
SELECT 'CREATE DATABASE headscale_gui OWNER postgres' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'headscale_gui') \gexec
REVOKE ALL ON DATABASE headscale_gui FROM PUBLIC;
GRANT CONNECT ON DATABASE headscale_gui TO "headscale-gui";
SQL
}

# Runs as the postgres system user (schema owner) and as the service user (everything else); neither can be reached by other users.
panel_command() {
    local user=$1
    shift
    (cd /opt/headscale-gui && runuser -u "$user" -- env PANEL__PROTECTIONKEYFILE=/etc/headscale-gui/protection.key \
        /usr/bin/dotnet /opt/headscale-gui/HeadscaleGui.dll "$@")
}

store_emergency_codes() {
    local codes project="${vault_project_name:-headscale}-emergencia"
    codes=$(panel_command headscale-gui emergency-codes --user "$admin_user") || die 'Não foi possível gerar os códigos de recuperação.'
    if [[ $vault_auto == 1 && $vault_dedicated == 1 ]]; then
        # A separate project: the panel's own identity is never given access to it.
        {
            printf '%s\n' "$vault_url" "$project" "$vault_env" "$vault_id" "$vault_client_secret" "$admin_user"
            printf '%s\n' "$codes"
        } | /usr/bin/python3 "$work/panel/deploy/infisical.py" emergency > /dev/null ||
            die 'Não foi possível guardar os códigos de recuperação no Infisical.'
        printf 'Códigos de recuperação de "%s" guardados no projeto "%s" do Infisical (a identidade do painel não tem acesso).\n' "$admin_user" "$project"
    else
        printf '\nCódigos de recuperação de "%s" (um por vez, se perder o aplicativo; não serão mostrados de novo):\n%s\n\n' "$admin_user" "$codes"
    fi
    unset vault_client_secret vault_id
}

prepare_panel_database() {
    step 'Criar as tabelas e o primeiro administrador do painel'
    install -d -m 0750 -o root -g headscale-gui /etc/headscale-gui
    head -c 32 /dev/urandom | base64 > "$work/protection.key"
    install -m 0640 -o root -g headscale-gui "$work/protection.key" /etc/headscale-gui/protection.key
    printf 'PANEL__PROTECTIONKEYFILE=/etc/headscale-gui/protection.key\n' >> /etc/headscale-gui/panel.env
    panel_command postgres migrate
    printf '%s\n' "$admin_password" | panel_command headscale-gui create-admin --user "$admin_user"
    unset admin_password
    store_emergency_codes
    cat > /usr/local/sbin/headscale-gui-admin <<'ADMIN'
#!/bin/sh
# Recovery from the server: headscale-gui-admin reset-2fa|set-password|enable-user|list-users|migrate [--user NAME]
set -eu
[ "$(id -u)" = 0 ] || { echo 'Execute como root (sudo).' >&2; exit 1; }
user=headscale-gui
[ "${1:-}" = migrate ] && user=postgres
cd /opt/headscale-gui
exec runuser -u "$user" -- env PANEL__PROTECTIONKEYFILE=/etc/headscale-gui/protection.key /usr/bin/dotnet /opt/headscale-gui/HeadscaleGui.dll "$@"
ADMIN
    chmod 0755 /usr/local/sbin/headscale-gui-admin
}

prompt_admin() {
    local again
    read -r -p 'Usuário do primeiro administrador do painel [admin]: ' admin_user
    admin_user=${admin_user:-admin}
    [[ $admin_user =~ ^[A-Za-z0-9._@+-]{3,64}$ ]] || die 'Use de 3 a 64 caracteres: letras, números e . _ @ + -'
    read -r -s -p 'Senha do administrador (mínimo 14 caracteres): ' admin_password
    printf '\n'
    read -r -s -p 'Repita a senha: ' again
    printf '\n'
    [[ $admin_password == "$again" ]] || die 'As senhas não conferem.'
    (( ${#admin_password} >= 14 )) || die 'A senha precisa de pelo menos 14 caracteres.'
}

headscale_cli() {
    env -u HEADSCALE_CLI_ADDRESS -u HEADSCALE_CLI_API_KEY "$local_headscale" --config "$config" "$@"
}

create_admin_key() {
    api_key=$(headscale_cli apikeys create --expiration 90d)
    valid_key "$api_key" || die 'Headscale não retornou uma chave de API válida.'
    if [[ $api_key == hskey-api-* ]]; then
        generated_prefix=${api_key:10:12}
    elif [[ $api_key == *.* ]]; then
        generated_prefix=${api_key%%.*}
    fi
}

store_vault_key() {
    if [[ $reuse_vault == 0 ]]; then
        printf '%s' "$api_key" |
            /usr/bin/python3 "$work/panel/deploy/infisical.py" create "$work/infisical.json"
    fi
    generated_prefix=
}

prompt_settings() {
    local label answer
    printf '1) Instalar Headscale e painel (TLS automático ou certificado próprio)\n'
    printf '2) Instalar o painel para um Headscale existente (API /api/v1)\n'
    read -r -p 'Opção [1/2]: ' mode
    case "$mode" in
        1)
            check_unused "$headscale" /etc/headscale /var/lib/headscale /etc/systemd/system/headscale.service
            if command -v headscale >/dev/null || unit_exists headscale.service || getent passwd headscale >/dev/null; then
                die 'Já existe uma instalação do Headscale. Escolha a opção 2.'
            fi
            check_free_port 443
            label='[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?'
            read -r -p 'Domínio do Headscale (ex.: vpn.empresa.com): ' domain
            [[ $domain =~ ^($label\.)+$label$ && ${#domain} -le 246 && ! $domain =~ ^[0-9.]+$ ]] ||
                die 'Informe um nome DNS válido.'
            read -r -p 'TLS [1=Let’s Encrypt automático, 2=Certificado PEM próprio] (1): ' tls_mode
            tls_mode=${tls_mode:-1}
            case "$tls_mode" in
                1) printf 'O DNS público deve apontar para este servidor e a porta TCP 443 precisa aceitar o desafio TLS-ALPN-01.\n' ;;
                2)
                    read -r -p 'Caminho da cadeia do certificado TLS (PEM): ' cert
                    read -r -p 'Caminho da chave privada TLS (PEM): ' tls_key
                    [[ -f $cert && -r $cert && -f $tls_key && -r $tls_key ]] || die 'Certificado ou chave inacessível.'
                    ;;
                *) die 'Escolha TLS automático ou certificado próprio.' ;;
            esac
            api_url="https://$domain"
            ;;
        2)
            read -r -p 'URL base do Headscale, sem /api/v1: ' api_url
            if [[ ! $api_url =~ ^https://[A-Za-z0-9.-]+(:[0-9]{1,5})?/?$ &&
                  ! $api_url =~ ^http://(127\.0\.0\.1|localhost)(:[0-9]{1,5})?/?$ ]]; then
                die 'Informe uma URL HTTPS ou HTTP em loopback, sem caminho.'
            fi
            ;;
        *) die 'Escolha 1 ou 2.' ;;
    esac
    prompt_vault
    prompt_key
    prompt_admin
    read -r -p 'Porta local do painel [5164]: ' panel_port
    panel_port=${panel_port:-5164}
    [[ $panel_port =~ ^[1-9][0-9]{3,4}$ ]] && ((panel_port >= 1024 && panel_port <= 65535)) ||
        die 'Escolha uma porta de 1024 a 65535.'
    check_free_port "$panel_port"
    step "Revisão: Headscale em $api_url e painel em loopback:$panel_port"
    read -r -p 'Instalar agora? [s/N] ' answer
    [[ $answer == [sS] ]] || exit 0
}

install_headscale() {
    local asset="headscale_${version}_linux_$arch"
    step "Baixar Headscale $version e conferir o SHA-256"
    curl --silent --show-error --fail --location --retry 2 \
        "https://github.com/juanfont/headscale/releases/download/v$version/$asset" -o "$work/headscale"
    printf '%s  %s\n' "$hash" "$work/headscale" | sha256sum --status -c ||
        die 'O binário do Headscale não corresponde ao SHA-256 publicado.'

    useradd --system --user-group --no-create-home --shell "$nologin" headscale
    install -m 0755 "$work/headscale" "$headscale"
    install -d -m 0750 -o root -g headscale /etc/headscale

    cat > "$config" <<YAML
server_url: $api_url
listen_addr: ":443"
metrics_listen_addr: ""
grpc_listen_addr: 127.0.0.1:50443
unix_socket: /run/headscale/headscale.sock
unix_socket_permission: "0770"
noise:
  private_key_path: /var/lib/headscale/noise_private.key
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
    path: /var/lib/headscale/db.sqlite
policy:
  mode: database
dns:
  magic_dns: true
  base_domain: tailnet.$domain
  override_local_dns: false
YAML
    if [[ $tls_mode == 1 ]]; then
        cat >> "$config" <<YAML
tls_letsencrypt_hostname: $domain
tls_letsencrypt_cache_dir: /var/lib/headscale/acme
tls_letsencrypt_challenge_type: TLS-ALPN-01
YAML
    else
        install -m 0640 -o root -g headscale "$cert" /etc/headscale/tls-cert.pem
        install -m 0640 -o root -g headscale "$tls_key" /etc/headscale/tls-key.pem
        cat >> "$config" <<'YAML'
tls_cert_path: /etc/headscale/tls-cert.pem
tls_key_path: /etc/headscale/tls-key.pem
YAML
    fi
    chown root:headscale "$config"
    chmod 0640 "$config"

    cat > /etc/systemd/system/headscale.service <<'UNIT'
[Unit]
Description=Headscale
Wants=network-online.target
After=network-online.target

[Service]
User=headscale
Group=headscale
RuntimeDirectory=headscale
StateDirectory=headscale
StateDirectoryMode=0750
ExecStart=/usr/local/bin/headscale --config /etc/headscale/config.yaml serve
AmbientCapabilities=CAP_NET_BIND_SERVICE
CapabilityBoundingSet=CAP_NET_BIND_SERVICE
NoNewPrivileges=yes
ProtectSystem=strict
ProtectHome=yes
PrivateTmp=yes
Restart=on-failure
RestartSec=5s

[Install]
WantedBy=multi-user.target
UNIT
    chmod 0644 /etc/systemd/system/headscale.service
    "$headscale" --config "$config" configtest
    systemctl daemon-reload
    systemctl start headscale.service
    step 'Aguardar o HTTPS do Headscale'
    wait_http --max-time 20 --resolve "$domain:443:127.0.0.1" "$api_url/version" ||
        die 'Headscale ou HTTPS indisponível. Confira DNS, TCP 443, certificado e journalctl -u headscale.service.'

    printf '{ "acls": [] }\n' > "$work/policy.hujson"
    "$headscale" --config "$config" policy set --file "$work/policy.hujson"
    local_headscale=$headscale
    create_admin_key
    systemctl enable headscale.service
}

install_panel() {
    step 'Instalar o painel e registrar seu serviço systemd'
    useradd --system --user-group --no-create-home --shell "$nologin" headscale-gui
    install -d -m 0755 "$panel"
    cp -R -- "$work/panel/." "$panel/"
    chmod -R a+rX "$panel"
    install -d -m 0700 /etc/headscale-gui
    printf 'HEADSCALE__BASE_URL=%s\nPANEL__PORT=%s\n' \
        "${api_url%/}" "$panel_port" > /etc/headscale-gui/panel.env
    if [[ $use_vault == 1 ]]; then
        install -m 0600 "$work/infisical.json" /etc/headscale-gui/infisical.json
        install -d -m 0755 "/etc/systemd/system/$unit.d"
        cat > "/etc/systemd/system/$unit.d/infisical.conf" <<'UNIT'
[Service]
Environment=HEADSCALE__INFISICALROTATION=true
LoadCredential=infisical.json:/etc/headscale-gui/infisical.json
ExecStart=
ExecStart=/usr/bin/python3 /opt/headscale-gui/deploy/infisical.py launch ${CREDENTIALS_DIRECTORY}/infisical.json
UNIT
        chmod 0644 "/etc/systemd/system/$unit.d/infisical.conf"
    else
        install -d -o headscale-gui -g headscale-gui -m 0700 /var/lib/headscale-gui
        printf '%s\n' "$api_key" > "$work/panel-api-key"
        install -o headscale-gui -g headscale-gui -m 0600 "$work/panel-api-key" /var/lib/headscale-gui/api-key
        printf 'HEADSCALE__API_KEY_FILE=/var/lib/headscale-gui/api-key\n' >> /etc/headscale-gui/panel.env
    fi
    generated_prefix=
    unset api_key

    cat > "/etc/systemd/system/$unit" <<'UNIT'
[Unit]
Description=SmartDev Business Headscale GUI
Wants=network-online.target postgresql.service
After=network-online.target headscale.service postgresql.service

[Service]
User=headscale-gui
Group=headscale-gui
WorkingDirectory=/opt/headscale-gui
EnvironmentFile=/etc/headscale-gui/panel.env
Environment=Panel__DataDirectory=/var/lib/headscale-gui
ExecStart=/usr/bin/dotnet /opt/headscale-gui/HeadscaleGui.dll
StateDirectory=headscale-gui
StateDirectoryMode=0700
NoNewPrivileges=yes
ProtectSystem=strict
ProtectHome=yes
PrivateTmp=yes
Restart=on-failure
RestartSec=5s

[Install]
WantedBy=multi-user.target
UNIT
    chmod 0644 "/etc/systemd/system/$unit"
    prepare_panel_database
    systemctl daemon-reload
    systemctl start "$unit"
    wait_http "http://127.0.0.1:$panel_port/" || die "Painel indisponível. Veja journalctl -u $unit."
    systemctl enable "$unit"
}

[[ $# -le 1 ]] || die 'Informe somente uma opção.'
case "${1:---console}" in
    --help|-h) printf 'Uso: bash %s --verify | sudo bash %s --console\n' "$0" "$0"; exit 0 ;;
    --verify) extract_bundle; printf 'Conteúdo do bundle verificado.\n'; exit 0 ;;
    --console) ;;
    *) die 'Opção inválida. Use --help.' ;;
esac

check_platform
nologin=$(command -v nologin || printf /usr/sbin/nologin)
exec 9>/run/headscale-gui-install.lock
flock -n 9 || die 'Já existe outro instalador em execução.'
extract_bundle
step 'SmartDev Business · Instalação do painel Headscale'
check_unused "$panel" /etc/headscale-gui /var/lib/headscale-gui /etc/systemd/system/headscale-gui.service /etc/systemd/system/headscale-gui.service.d
if unit_exists "$unit" || getent passwd headscale-gui >/dev/null; then
    die 'Já existe uma instalação do painel. Veja systemctl status headscale-gui.'
fi
use_vault=0
vault_auto=0
vault_dedicated=0
vault_project_name=
vault_org=
reuse_vault=0
generate_local=0
prompt_settings

step 'Instalar as dependências'
pkg_refresh
ensure_tool curl
ensure_dotnet
install_database
if [[ $use_vault == 1 ]]; then
    [[ -x /usr/bin/python3 ]] || pkg_install "$(pkg_name python3)"
    step 'Validar acesso ao Infisical'
    prepare_vault
fi
if [[ $mode == 1 ]]; then install_headscale; elif [[ $generate_local == 1 ]]; then create_admin_key; fi
verify_api || die "Não foi possível autenticar na API $api_url. Confira DNS, TLS e a chave."
if [[ $use_vault == 1 ]]; then
    step 'Confirmar a chave no Infisical'
    store_vault_key
fi
install_panel

step 'Instalação concluída'
printf 'Na sua estação, abra um túnel SSH:\n  ssh -N -L 127.0.0.1:%s:127.0.0.1:%s USUARIO@SERVIDOR\n' "$panel_port" "$panel_port"
printf 'Abra http://127.0.0.1:%s no navegador.\n' "$panel_port"
printf '\nPortas de ENTRADA a liberar no firewall (o instalador não altera o firewall):\n'
printf '  443/tcp   acesso ao painel, se você publicar atrás de um proxy HTTPS\n'
printf '  3478/udp  somente se este servidor também for o DERP embutido do Headscale\n'
printf 'O painel escuta só em 127.0.0.1:%s e o PostgreSQL só no socket local.\n' "$panel_port"
exit 0
__HEADSCALE_GUI_ARCHIVE_BELOW__
