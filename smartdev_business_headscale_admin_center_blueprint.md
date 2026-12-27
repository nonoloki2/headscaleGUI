# SmartDev Business — Headscale Administration Center
> **Blueprint de Arquitetura de Interface, Menus e Especificação Funcional**  
> Stack alvo: **.NET 10 / Blazor Server (BFF)** + **Headscale REST API**  
> Identidade Visual: **SmartDev Business** (*Fluent Design, Dark/Light Mode*)

---

## 1. Visão Geral e Objetivo

Este documento define o mapa completo de telas, menus, submenus e ações do **SmartDev Business — Headscale Administration Center**. O objetivo é fornecer uma especificação estruturada para desenvolvimento (humano ou assistido por IA), espelhando a organização lógica e ergonômica de painéis Zero Trust modernos, porém com identidade própria e focado 100% no **Headscale** (self-hosted, sem limite de licenças por usuário).

### Princípio de Arquitetura (BFF — Backend for Frontend)
* A **API Key administrativa do Headscale** reside exclusivamente no backend **.NET 10 / Blazor Server** (via variáveis de ambiente / secrets).
* O navegador do administrador **nunca** acessa a API do Headscale diretamente.
* A comunicação ocorre em rede interna (`http://127.0.0.1:8080/api/v1` ou rede interna Docker) via `HttpClientFactory`.
* Atualizações de status em tempo real utilizam os circuitos **SignalR** nativos do Blazor Server.

---

## 2. Estrutura Global do Layout (Shell)

Todas as rotas compartilham o mesmo layout base (`MainLayout.razor`):

* **Sidebar Esquerda (Fixa no desktop / Colapsável no mobile)**
  * **Header da marca:** Logotipo circular SVG + `SmartDev Business` / *Headscale Admin Center*.
  * **Grupos de navegação:** Conforme o mapa da Seção 3.
  * **Footer da sidebar:** Card de status da conexão BFF (`127.0.0.1:8080`), versão do Headscale e indicador `.NET 10 • SignalR`.
* **Topbar Superior**
  * *Breadcrumb* dinâmico da tela atual (ex.: `Network / Machines / vdi-router-01`).
  * Busca global rápida (`Ctrl + K`): filtra máquinas, IPs, usuários ou tags.
  * Botão rápido: **`+ Add device`** (abre modal de instrução / geração de Pre-Auth Key).
  * Alternador de tema (**Dark / Light Mode**).
  * Menu do usuário logado (Avatar, nome, papel RBAC: `Super Admin` / `Operator` / `Auditor`, botão *Sair*).

---

## 3. Mapa Completo de Menus, Submenus e Telas

| Grupo | Menu | Rota Blazor | Suporte Headscale API |
| :--- | :--- | :--- | :--- |
| **Visão Geral** | Dashboard | `/dashboard` | Agregado (Nodes, Routes, Users) |
| **Network** | Machines | `/machines` | Total (REST API) |
| **Network** | Services (Subnets & Exit Nodes) | `/services` | Total (REST API) |
| **Network** | Apps *(Opcional / Futuro)* | `/apps` | Não nativo (Custom Backend) |
| **Network** | DNS | `/dns` | Parcial (`config.yaml`) |
| **Access & Identity** | Access Controls (ACLs) | `/acls` | Total (Modo *database*) |
| **Access & Identity** | Users | `/users` | Total (REST API) |
| **Observability** | Logs & Audit | `/logs` | Nativo na UI (Banco local) |
| **Settings** | Keys (Pre-Auth & API) | `/settings/keys` | Total (REST API) |
| **Settings** | General | `/settings/general` | Nativo na UI |
| **Settings** | User & Access Management (RBAC) | `/settings/rbac` | Nativo na UI (Entra ID / OIDC) |

---

### 3.1 Grupo: Visão Geral

#### `Dashboard` — Rota: `/dashboard`
* **Objetivo:** Resumo executivo e operacional em tempo real (foco em saúde da malha e disponibilidade de acesso às VDIs do Omnissa/VMware Horizon).
* **Componentes:**
  * **Cards KPI:**
    * Total de Máquinas (`Online` vs. `Offline` vs. `Pendentes`).
    * Subnet Routers (HA) ativos (ex.: `2 / 2` anunciando rotas do Horizon).
    * Usuários / Namespaces cadastrados (sem limite de licença).
    * Dispositivos aguardando aprovação manual (com link direto para `/machines?status=pending`).
  * **Gráfico de Status / Tráfego (24h):** Visão de conexões ativas e latência média.
  * **Atividade Recente:** Últimos 5 eventos registrados no log de auditoria.

---

### 3.2 Grupo: Network

#### `Machines` — Rota: `/machines`
* **Objetivo:** Gestão central de todos os dispositivos (nodes) conectados à rede.
* **Barra de Ferramentas:**
  * Busca por nome, IP (`100.64.x.x`), usuário ou tag.
  * Filtros: `Todos` | `Online` | `Offline` | `Subnet Routers` | `Pendentes` | `Expirando`.
  * Botão **`+ Add device`**.
* **Tabela Principal:**
  * `Machine` (Hostname + SO + status Online/Offline + badges `Subnet`, `Exit Node`, `Pending`).
  * `Addresses` (IPv4 virtual `100.64.x.x` e IPv6 com botão copiar).
  * `User / Tag` (Proprietário ou tags como `tag:vdi-router`, `tag:vdi-users`).
  * `Version` (Versão do cliente instalado).
  * `Last seen` (`Connected` ou tempo decorrido).
  * **Ações por linha (`...`):**
    * *View details* (`/machines/{id}`)
    * *Approve device* (quando pendente)
    * *Edit route settings...* (aprovar/revogar rotas anunciadas)
    * *Edit ACL tags...*
    * *Rename machine...*
    * *Disable / Enable key expiry*
    * *Expire key now*
    * *Remove / Delete machine*

#### Sub-tela: `Machine Details` — Rota: `/machines/{id}`
* **Cabeçalho:** Nome, status, IP e ações rápidas (*Expire*, *Delete*).
* **Cards de Detalhe:**
  * *Machine Details:* Creator/User, OS, Client Version, Machine Key, Node Key, Created at, Key Expiry.
  * *Addresses:* IPv4, IPv6 e FQDN MagicDNS.
  * *Subnets:* Lista de CIDRs anunciados (ex.: `10.10.20.10/32`) com *toggle switch* para aprovar/desabilitar cada rota.
  * *Tags:* Chips das tags associadas com botão de edição.

#### `Services` (Subnet Routers & Exit Nodes) — Rota: `/services`
* **Objetivo:** Visão consolidada exclusiva de roteadores de rede (ideal para gerenciar o acesso em Alta Disponibilidade ao Horizon Connection Server / UAG).
* **Sub-abas:**
  * **Subnet Routers:** Tabela com `Prefixo CIDR`, `Descrição`, `Máquinas anunciando (HA)`, `Status` e botão `Aprovar / Desativar`.
  * **Exit Nodes:** Lista de nós oferecendo saída completa para a internet com toggle de aprovação.

#### `Apps` *(Módulo Futuro)* — Rota: `/apps`
* **Objetivo:** Espelhar o conceito de roteamento seletivo por domínio (SaaS / *IP Allowlist*).
* **Nota técnica:** Não é nativo da API do Headscale. Pode ser implementado futuramente combinando automação de rotas + Split DNS no backend.

#### `DNS` — Rota: `/dns`
* **Objetivo:** Gestão de resolução de nomes interna.
* **Seções:**
  * **Base Domain:** Ex.: `vdi.smartdevbusiness.local`.
  * **MagicDNS:** Toggle habilitar/desabilitar.
  * **Global Nameservers:** Lista de DNS padrão.
  * **Split DNS:** Encaminhamento por domínio (ex.: `*.empresa.local` → DNS do Active Directory).
* **Nota técnica:** No Headscale, essas opções ficam no `config.yaml`. O backend Blazor pode exibir em modo leitura ou editar o YAML com validação e *reload* do serviço.

---

### 3.3 Grupo: Access & Identity

#### `Access Controls (ACLs)` — Rota: `/acls`
* **Objetivo:** Controle Zero Trust definindo quem acessa qual destino e em qual porta (ex.: restringir `group:vdi-users` apenas às portas `443`, `8443` e `4172` do Horizon VDI).
* **Sub-abas:**
  * **HuJSON Editor:** Editor de código com destaque de sintaxe, botão **Validar Sintaxe**, botão **Diff** e botão **Salvar Política**.
  * **Visual Policy Preview:** Visualização legível gerada a partir do JSON (`Origem` → `Destino` → `Portas`).
  * **ACL Tests:** Validação rápida de cenários de acesso.
  * **Tags & Groups:** Gestão de `groups` e `tagOwners`.

#### `Users` — Rota: `/users`
* **Objetivo:** Gestão de namespaces (departamentos ou usuários) no Headscale.
* **Componentes:**
  * Botão **`+ Novo Usuário`**.
  * Cards/Tabela com `Namespace`, `Descrição`, `Quantidade de Nodes` (clicável) e ações (*Renomear*, *Ver Máquinas*, *Remover*).

---

### 3.4 Grupo: Observability

#### `Logs & Audit` — Rota: `/logs`
* **Objetivo:** Rastreabilidade de alterações administrativas e conformidade.
* **Sub-abas:**
  * **Audit Logs (UI):** Data/hora, Autor, Categoria (`Aprovação`, `Rotas HA`, `ACL`, `Pre-Auth`), Descrição e IP de origem (persistido em banco local da aplicação Blazor, ex.: PostgreSQL ou SQLite).
  * **Headscale System Logs:** Visualizador somente leitura dos logs do daemon.
* **Recursos:** Busca textual, filtro por categoria e botão **Export CSV**.

---

### 3.5 Grupo: Settings

#### `Keys` — Rota: `/settings/keys`
* **Objetivo:** Gestão de chaves de provisionamento e integração.
* **Sub-abas:**
  * **Pre-Auth Keys:** Geração (com `User`, `Expiration`, `Tags`, `Reusable`, `Ephemeral`), listagem, cópia e revogação.
  * **API Keys (Headscale):** Gestão das chaves REST utilizadas pela própria UI ou automações.

#### `General` — Rota: `/settings/general`
* **Objetivo:** Parâmetros globais da conexão com o Headscale e preferências da UI.
* **Seções:**
  * **Headscale REST API:** URL interna (`http://127.0.0.1:8080/api/v1`), API Key mascarada e botão **Testar Conexão**.
  * **SignalR Sync:** Intervalo de *polling* automático de nodes.
  * **Branding:** Nome da organização e tema padrão.

#### `User & Access Management (RBAC)` — Rota: `/settings/rbac`
* **Objetivo:** Controle de acesso ao **painel administrativo** (separado dos usuários da malha VPN).
* **Papéis sugeridos:**
  * **Super Admin:** Acesso total (ACLs, API Keys, Settings, RBAC).
  * **Operator (N1/N2):** Aprova máquinas, gerencia rotas e gera Pre-Auth Keys (sem editar ACLs).
  * **Auditor:** Somente leitura em Dashboard, Machines e Logs.

---

## 4. Roteiro de Implementação (.NET 10 / Blazor Server)

1. **Fase 1 — Shell & Mocks:** Criar o projeto .NET 10 Blazor Server com o `MainLayout.razor`, sidebar, rotas da Seção 3 e serviços em memória (mocks) para validação visual.
2. **Fase 2 — Integração Headscale API:** Implementar `HeadscaleApiClient` tipado via `HttpClientFactory` lendo `HEADSCALE__BASE_URL` e `HEADSCALE__API_KEY` do ambiente, conectando `Machines`, `Services (Routes)`, `Users`, `Keys` e `ACLs`.
3. **Fase 3 — Segurança & Auditoria:** Adicionar autenticação **Microsoft Entra ID (OIDC)** (ou ASP.NET Core Identity), RBAC por papel e persistência de Audit Logs em PostgreSQL/SQLite.
4. **Fase 4 — Hardening & Deploy:** Publicar em container ou serviço Linux endurecido (Ubuntu Server LTS / AlmaLinux), mantendo a API do Headscale exposta **apenas** em rede interna.