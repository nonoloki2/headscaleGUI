# Headscale GUI

> **Primeira vez?** Siga o [Manual de configuração passo a passo](docs/MANUAL-CONFIGURACAO.md): instalação, login, primeiro usuário, primeiro dispositivo e regras de acesso, escrito para quem não é técnico.

Painel de administração self-hosted para Headscale, com a identidade SmartDev Business. O painel usa .NET 10 e Blazor Server. O backend envia as solicitações para a API do Headscale e guarda a credencial administrativa.

## Abrir a demonstração

Na raiz do repositório, no PowerShell com o SDK .NET 10 instalado:

```powershell
$env:HEADSCALE__DEMO = 'true'
dotnet run --project src/HeadscaleGui
```

Abra [localhost:5164](http://localhost:5164). A demonstração usa dados fictícios e aceita apenas consultas.

## Instalar em qualquer distribuição Linux

O instalador **HeadscaleGUI-Linux.bundle** tem um assistente de terminal. Ele contém o painel publicado, baixa as dependências pelo gerenciador de pacotes da própria distribuição (apt, dnf, yum, zypper ou pacman) e configura os serviços systemd. É um instalador só: o mesmo arquivo serve para Ubuntu, Debian, AlmaLinux, Red Hat, Fedora, openSUSE e Arch. O runtime ASP.NET Core 10 vem do repositório da distribuição; se ela ainda não o tiver, o instalador usa o instalador oficial da Microsoft, que confere o checksum. Exige systemd e um terminal interativo. O servidor deve ter acesso à internet e usar x86_64 ou aarch64. Use uma versão atualizada do AlmaLinux 10 com o pacote `aspnetcore-runtime-10.0` disponível.

### Preparar e transferir o bundle

Para gerar o arquivo no PowerShell na raiz do repositório, com .NET SDK 10 e `tar` instalados:

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File scripts/build-bundle.ps1
```

O script escreve o bundle e seu SHA-256 em `dist/`. Copie ambos para o servidor:

```powershell
scp dist/HeadscaleGUI-Linux.bundle dist/HeadscaleGUI-Linux.bundle.sha256 USUARIO@SERVIDOR:
```

### Executar no servidor

```bash
sha256sum -c HeadscaleGUI-Linux.bundle.sha256
bash HeadscaleGUI-Linux.bundle --verify
sudo bash HeadscaleGUI-Linux.bundle --console
```

- **Instalação nova**. Informe o domínio e escolha entre o Let's Encrypt automático e um certificado PEM próprio. Com Let's Encrypt, o Headscale emite e renova o certificado pelo desafio TLS-ALPN-01. O DNS público precisa apontar para o servidor, o domínio também precisa resolver a partir dele e a porta TCP 443 precisa chegar diretamente ao Headscale. O assistente instala o Headscale 0.29.9 com SQLite, gera a chave administrativa de 90 dias e inicia com uma política que nega tráfego entre dispositivos. O firewall permanece sob controle do administrador. [TLS no Headscale](https://headscale.net/0.29.5/ref/tls/)
- **Headscale existente**. Informe a URL base de uma API compatível com `/api/v1`. Se o CLI e `/etc/headscale/config.yaml` estiverem nesta máquina e configurados para o serviço local, o assistente oferece a criação da chave. Para um servidor remoto, forneça uma chave existente ou leia uma já cadastrada no Infisical. [API do Headscale 0.29.9](https://github.com/juanfont/headscale/blob/v0.29.9/docs/ref/api.md)

### Infisical (opcional)

Se escolher o Infisical, o assistente pode preparar tudo sozinho. Informe a URL HTTPS, o ambiente, a pasta e o nome do segredo, mais as credenciais (Universal Auth) de uma **identidade de instalação**. Para um projeto novo, deixe o ID do projeto em branco e dê um nome. O assistente cria o projeto, o ambiente se faltar, a pasta e as subpastas, e uma **identidade exclusiva do painel** com um papel restrito: ler, criar e renovar somente o segredo naquela pasta e ambiente. Só essa identidade fica gravada no servidor. Papéis restritos por pasta exigem o plano Enterprise do Infisical; sem ele, em um projeto novo o assistente usa o papel `member`, que fica limitado a esse projeto exclusivo, e em um projeto existente ele recusa em vez de dar acesso amplo. A identidade de instalação é usada apenas durante a instalação e nunca é gravada. Ela precisa de permissão para criar projetos e identidades na organização; para um projeto existente, informe também o ID da organização e conceda permissão de criar pastas e papéis no projeto. Se preferir preparar o Infisical à mão, responda não à criação automática, crie a pasta antes e use uma identidade com leitura e edição (e criação, se o instalador for cadastrar um segredo novo). O assistente cria e relê o segredo para validar a gravação. Se o nome já existir, escolha reutilizar a chave existente no modo **Headscale existente** ou use um nome novo. Os caminhos da API vêm da documentação do Infisical e foram testados com um Infisical simulado (`python3 -m unittest scripts/test_infisical.py`) e com um Infisical auto-hospedado real (versão 0.167): projeto, pastas, identidade, criação, releitura e renovação do segredo funcionaram, e a identidade do painel recebeu 403 ao tentar criar projetos ou identidades. O Infisical Cloud e o plano Enterprise não foram testados. [Universal Auth](https://infisical.com/docs/api-reference/endpoints/universal-auth/login) · [API de segredos](https://infisical.com/docs/api-reference/endpoints/secrets/create)

Com o cofre, o serviço busca a chave do Headscale ao iniciar. O servidor guarda somente a configuração e a credencial de acesso ao cofre em `/etc/headscale-gui/infisical.json`, arquivo root de modo 0600 entregue ao serviço via `LoadCredential` do systemd. A inicialização depende da disponibilidade do Infisical. Sem o cofre, o instalador guarda a chave em `/var/lib/headscale-gui/api-key`, de modo 0600 e pertencente ao usuário de serviço dedicado.

Abra **Configurações → Segurança** e selecione **Renovar chave administrativa** enquanto a chave atual ainda estiver válida. O painel testa a substituta, grava no arquivo protegido ou no Infisical e só depois revoga a anterior. A troca usa 90 dias de validade e dispensa reiniciar o painel. Use uma chave exclusiva do painel, pois a renovação também afeta qualquer outro serviço que compartilhe a credencial anterior. Se a chave já expirou, gere outra pelo CLI, atualize o cofre ou o arquivo protegido e reinicie o painel. Instalações configuradas apenas com `HEADSCALE__API_KEY` podem consultar o vencimento. A renovação requer `HEADSCALE__API_KEY_FILE` apontando para um arquivo gravável pelo serviço ou a configuração de Infisical do bundle atualizado. O material TLS do Let's Encrypt e as chaves internas da rede ficam com o serviço Headscale em `/var/lib/headscale`. Inclua esse diretório no backup do servidor. A auditoria do painel fica em `/var/lib/headscale-gui/audit.jsonl`.

### Acesso ao painel (login, segundo fator e perfis)

O painel pede login. Os usuários ficam em um PostgreSQL instalado pelo próprio assistente, acessado só pelo socket Unix local com autenticação `peer`: não há porta de rede nem senha de banco. O serviço usa o papel `headscale-gui` (só leitura e escrita de dados); as tabelas são criadas por `migrate`, executado como o usuário `postgres`.

- **Perfis:** Administrador (tudo, inclusive usuários), Operador (altera a rede) e Leitor (só consulta). A regra vale no servidor: um Leitor não consegue alterar nada nem chamando a página diretamente.
- **Primeiro administrador:** o assistente pergunta usuário e senha (mínimo 14 caracteres). No primeiro login a pessoa cadastra o aplicativo autenticador (TOTP) lendo um QR; antes disso nenhuma sessão é criada.
- **Segundo fator:** o segredo TOTP e os 10 códigos de recuperação (uso único) ficam **cifrados** (AES-256-GCM) no banco; a chave fica em `/etc/headscale-gui/protection.key`, legível só por root e pelo serviço. Não são hashes: o painel precisa do segredo para validar o código.
- **Conta de emergência:** com o Infisical e a identidade exclusiva, os códigos de recuperação do primeiro administrador vão para um projeto separado (`<projeto>-emergencia`) que a identidade do painel não consegue ler. Sem isso, o assistente mostra os códigos uma única vez na tela.
- **Bloqueio:** 5 senhas erradas bloqueiam a conta por 15 minutos. Sessões duram 8 horas e são encerradas ao desativar o usuário ou trocar o perfil.
- **Recuperação no servidor (root):** `headscale-gui-admin list-users | reset-2fa --user NOME | set-password --user NOME | enable-user --user NOME`. A nova senha é lida da entrada padrão, nunca de argumentos.
- **Portas:** o assistente não altera o firewall. Libere apenas as de entrada: 443/tcp (se publicar o painel atrás de um proxy HTTPS) e 3478/udp (somente se este servidor for o DERP embutido do Headscale). O painel escuta em 127.0.0.1 e o PostgreSQL só no socket.
- Testes automáticos: `dotnet test tests/HeadscaleGui.Tests`.
- **Ainda não existe:** login com Entra ID, trilha de auditoria no banco com encadeamento, alertas e histórico de ACL com reversão.

### Abrir o painel

Na sua estação, conecte-se pelo SSH com o encaminhamento local habilitado:

```sh
ssh -N -L 127.0.0.1:5164:127.0.0.1:5164 USUARIO@SERVIDOR
```

Abra [127.0.0.1:5164](http://127.0.0.1:5164) e selecione **Configurações → Geral → Testar conexão**. Ajuste a porta no comando e no navegador se tiver escolhido outra. Entre com o administrador criado na instalação.

Para diagnosticar, execute `sudo systemctl status headscale headscale-gui` e `sudo journalctl -u headscale -u headscale-gui -n 80`. O assistente evita sobrescrever instalações. Se houver uma falha parcial, confira os serviços e diretórios já criados antes de retomar. Se o Headscale estiver saudável e somente a instalação do painel estiver pendente, use a opção de conexão ao Headscale existente.

Referências: [instalação do Headscale por binário](https://docs.headscale.org/setup/install/official/) · [configuração do Headscale 0.29.9](https://github.com/juanfont/headscale/blob/v0.29.9/config-example.yaml).

## Instalar o laboratório no WSL

O script usa o binário oficial do Headscale **0.29.9** para Linux amd64 ou arm64, verifica o SHA-256 publicado e mantém dados e configuração em `~/.local/share/headscale-gui-lab` (ou em `$XDG_DATA_HOME`). Requer Bash, curl e ferramentas GNU básicas. O serviço fica em primeiro plano e escuta em `127.0.0.1:8080`.

Na raiz do repositório, em um PowerShell com acesso à distribuição WSL:

```powershell
wsl --list --verbose
wsl -- bash scripts/headscale-wsl.sh install
wsl -- bash scripts/headscale-wsl.sh serve
```

No segundo PowerShell, na mesma pasta, inicialize a política do laboratório uma vez e conecte o backend. A política inicial nega tráfego entre dispositivos até que você adicione regras.

```powershell
wsl -- bash scripts/headscale-wsl.sh init
$env:HEADSCALE__DEMO = 'false'
$env:HEADSCALE__BASE_URL = 'http://127.0.0.1:8080'
$env:HEADSCALE__API_KEY = (wsl -- bash scripts/headscale-wsl.sh api-key).Trim()
dotnet run --project src/HeadscaleGui
```

Em **Configurações → Geral**, selecione **Testar conexão**. Em **Usuários**, crie a primeira conta. Em **Chaves**, gere uma chave de pré-autorização para registrar um cliente de teste que consiga alcançar a URL do laboratório. O painel usa a API `/api/v1` do [Headscale 0.29.9](https://github.com/juanfont/headscale/blob/v0.29.9/docs/ref/api.md).

## Notificações do painel

O sininho da barra superior reúne alertas acionáveis. Ele mostra chave administrativa com até 14 dias de validade, falhas de conexão administrativa, dispositivos que expiram em até 7 dias e rotas anunciadas que ainda precisam de revisão. Cada alerta abre a tela correspondente. O painel atualiza esses dados a cada cinco minutos enquanto a interface estiver aberta e oferece atualização manual.

## Estado da implementação

| Área | Implementação |
| --- | --- |
| Painel e dispositivos | Resumo, busca por nome, IP, usuário e tag, detalhes, registro, renomeação, tags, expiração e remoção. |
| Rotas e nós de saída | Visão por prefixo, indicação de disponibilidade e edição das aprovações nos detalhes do dispositivo. |
| Usuários e chaves | Cadastro, renomeação e remoção de usuários. Criação, listagem, expiração e remoção de chaves. |
| Controle de acesso | Editor HuJSON, comparação com a versão carregada e validação no servidor, incluindo o bloco de testes suportado pelo Headscale. Salvamento em modo `database`. |
| Auditoria | Mutações feitas pelo painel, guardadas em `src/HeadscaleGui/data/audit.jsonl` em execução pelo projeto. A tela mostra os últimos 200 eventos e permite exportar a consulta. |
| Pendências | Administração de DNS, conectores de aplicativos, identidade e papéis do painel, logs do daemon e métricas históricas. |

O painel exige login com segundo fator e escuta apenas em loopback; acesse por túnel SSH ou proxy HTTPS. O blueprint descreve o restante da arquitetura e do mapa de telas. [Blueprint](smartdev_business_headscale_admin_center_blueprint.md)
