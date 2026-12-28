# Manual de configuração — Smart Dev Business · Headscale Administration Center

Este manual é para quem **nunca configurou isso antes**. Siga os passos na ordem, sem pular. Em cada passo há um aviso **"Deu certo quando…"**: se você não vir aquilo, pare e vá para a parte *Se algo der errado*, no fim.

---

## 1. O que é cada coisa (leia uma vez)

Pense numa **rede privada da empresa pela internet**: computadores e celulares, onde quer que estejam, conversam entre si como se estivessem na mesma sala, com tudo protegido.

| Nome | O que é, em uma frase |
|---|---|
| **Headscale** | O "porteiro" da rede privada. Fica em um servidor e decide quem entra. |
| **Painel (este programa)** | A tela do navegador onde você manda no porteiro, sem digitar comandos. |
| **Agente (Tailscale)** | O programa que se instala em cada computador ou celular para ele entrar na rede. |
| **Usuário** | Um "grupo" de dispositivos (por exemplo, `joao` ou `escritorio`). Não tem senha. |
| **Dispositivo** | Um computador, celular ou servidor que entrou na rede. |
| **Chave de pré-autorização** | Uma senha de uso único que deixa um dispositivo entrar sem você aprovar na hora. Vence sozinha. |
| **Controle de acesso (ACL)** | A lista de quem pode falar com quem. |
| **Login do painel** | O usuário, a senha e o código do celular para abrir **este painel**. Não é o mesmo que "Usuário" acima. |

> **Importante:** quando a rede é nova, **ninguém consegue falar com ninguém** (é de propósito, por segurança). Você libera no passo 7.

---

## 2. O que você precisa ter antes

1. **Um servidor Linux** (Ubuntu, Debian, AlmaLinux, Fedora…) com acesso de administrador (`sudo`) e conexão à internet.
2. **Um nome de endereço (domínio)** que aponte para o IP desse servidor, por exemplo `headscale.suaempresa.com.br`. Sem isso os agentes não sabem onde se conectar.
   - Peça a quem cuida do seu domínio: *"crie um registro do tipo A de `headscale` para o IP do servidor"*.
3. A **porta 443 (TCP)** do servidor liberada para a internet.
4. O arquivo **`HeadscaleGUI-Linux.bundle`** (e o `.sha256` que vem junto).
5. No seu computador: um **aplicativo autenticador** no celular (Google Authenticator, Microsoft Authenticator, Authy…).

---

## 3. Instalar no servidor

### 3.1 Copiar os arquivos para o servidor

No seu computador, abra o PowerShell na pasta onde estão os arquivos e rode (troque `USUARIO` e `SERVIDOR`):

```
scp HeadscaleGUI-Linux.bundle HeadscaleGUI-Linux.bundle.sha256 USUARIO@SERVIDOR:
```

### 3.2 Conferir e instalar

Conecte no servidor (`ssh USUARIO@SERVIDOR`) e rode, **uma linha por vez**:

```
sha256sum -c HeadscaleGUI-Linux.bundle.sha256
sudo bash HeadscaleGUI-Linux.bundle --console
```

**Deu certo quando…** o primeiro comando mostra `OK`.

### 3.3 Responder o assistente

O assistente faz perguntas em português. Respostas recomendadas:

| Pergunta | O que responder |
|---|---|
| Opção `[1/2]` | **1** (instala o Headscale e o painel). Use **2** só se já existe um Headscale funcionando. |
| Domínio | O endereço do passo 2 (ex.: `headscale.suaempresa.com.br`). |
| Let's Encrypt ou certificado próprio | **Let's Encrypt** (o certificado é automático e gratuito). |
| Usuário do primeiro administrador | Aperte Enter para `admin`, ou escolha outro. |
| Senha do administrador | Uma **frase longa** (mínimo 14 caracteres). Ex.: `cavalo-bateria-grampo-9`. Anote num lugar seguro. |
| Usar o Infisical? | **N**, a menos que você já use o Infisical (cofre de senhas). |
| Instalar agora? | **s** |

Ao terminar, o assistente mostra um resumo com as **portas** que você precisa liberar no firewall. Ele **não mexe no firewall sozinho**.

**Deu certo quando…** aparece `== Instalação concluída ==`.

> Se o Infisical foi usado, os códigos de recuperação do administrador ficam guardados lá. Sem ele, o assistente **mostra os códigos uma única vez na tela**: **copie e guarde**.

---

## 4. Abrir o painel pela primeira vez

O painel fica **escondido de propósito**: só abre dentro do próprio servidor. Você chega nele por um "túnel".

1. No seu computador, abra o PowerShell e deixe esta janela **aberta** (ela parece travada; é normal):

   ```
   ssh -N -L 127.0.0.1:5164:127.0.0.1:5164 USUARIO@SERVIDOR
   ```

2. No navegador, abra: **http://127.0.0.1:5164**

3. Aparece a tela de login com a logo da Smart Dev Business. Digite o usuário e a senha do passo 3.3.

4. **Cadastrar o código do celular (2º fator):**
   - Abra o aplicativo autenticador no celular e escolha **adicionar conta / ler QR**.
   - Aponte para o QR da tela e digite o **código de 6 números** que o aplicativo mostrar.
   - Se a tela mostrar **códigos de recuperação**, copie e guarde todos. Cada um serve **uma única vez**, se você perder o celular.

**Deu certo quando…** você vê o **Painel** com o menu à esquerda.

---

## 5. Criar o primeiro Usuário (grupo de dispositivos)

1. Menu **Usuários** → botão **＋ Novo usuário**.
2. Em **Usuário**, escreva um nome curto, sem espaços (ex.: `escritorio` ou o nome da pessoa). Os outros campos são opcionais.
3. Clique em **Salvar**.

**Deu certo quando…** o nome aparece na lista.

---

## 6. Colocar o primeiro dispositivo na rede

Existem dois jeitos. **Use o A** se for sua primeira vez.

### Jeito A — com chave de pré-autorização (mais fácil)

**No painel:**
1. Menu **Chaves** → aba **Pré-autorização**.
2. Escolha o **Usuário** (o do passo 5). Em **Validade em horas**, deixe `1`.
3. Clique em **Gerar chave** e depois em **Copiar**.

> **Uma chave serve para um único aparelho.** Para entrar com mais de um, gere **uma chave nova para cada aparelho**. (Se preferir uma chave que sirva para vários, marque **Reutilizável** antes de gerar, mas lembre que ela é mais arriscada: guarde-a bem e apague-a depois.)

**No computador ou celular que vai entrar:**
1. **Instale o agente (Tailscale):**
   - **Windows:** abra o PowerShell e rode `winget install tailscale.tailscale`.
   - **Celular:** instale o app **Tailscale** da loja (Android/iPhone). Veja a nota abaixo.
   - **Linux:** `curl -fsSL https://tailscale.com/install.sh | sh`
2. **Conecte no seu Headscale** (cole a chave que copiou):

   ```
   tailscale up --login-server https://headscale.suaempresa.com.br --auth-key COLE_A_CHAVE_AQUI
   ```

**Deu certo quando…** em **Dispositivos** (no painel) o aparelho aparece com um endereço `100.x.x.x`.

### Jeito B — com código de registro

1. No aparelho, rode: `tailscale up --login-server https://headscale.suaempresa.com.br`
2. Ele mostra um endereço (link). Abra-o: aparece um **código de registro**.
3. No painel: menu **Dispositivos** → **Adicionar dispositivo** → escolha o **Usuário**, cole o código e clique em **Registrar dispositivo**.

> **Celular:** nos apps de Android e iPhone, o endereço do servidor próprio é informado nas configurações do app (procure "Usar servidor alternativo / Custom login server" ou algo parecido). O nome da opção muda conforme a versão do app. O mais fácil é entrar pelo Jeito A em um computador primeiro.

> ⚠️ **Atenção, computador que já usa o Tailscale oficial:** o agente fica em **uma rede por vez**. Se você apontar para o seu Headscale, ele **sai da rede antiga** e perde o que dependia dela (por exemplo, o acesso a outro servidor). Para aprender e testar, use um computador ou celular **que não dependa da rede antiga**.

---

## 7. Liberar quem fala com quem (obrigatório)

Sem este passo, os dispositivos estão na rede mas **não se enxergam**.

1. Menu **Controle de acesso**.
2. No campo **Rascunho**, apague o conteúdo e cole **isto** (libera todos para todos; bom para começar e testar):

   ```
   {
     "acls": [
       { "action": "accept", "src": ["*"], "dst": ["*:*"] }
     ]
   }
   ```
3. Clique em **Validar política**. Deve aparecer que está válida.
4. Clique em **Salvar política**.

**Deu certo quando…** dois aparelhos conseguem se acessar pelo endereço `100.x.x.x`. Para testar, em um aparelho rode `tailscale ping 100.64.0.2` (troque pelo endereço do outro, que aparece em **Dispositivos**). A resposta esperada é `pong from … in … ms`.

Antes da regra, o outro aparelho **nem aparece** na lista do `tailscale status`. Depois de salvar, ele aparece em poucos segundos.

> Depois que tudo funcionar, **restrinja** as regras (por exemplo, só o grupo do escritório acessar o servidor). "Todos para todos" é prático para testar, mas é o menos seguro.

---

## 8. Dar acesso à rede interna do escritório (opcional)

Para que quem está fora alcance, por exemplo, a impressora `192.168.1.50` do escritório:

1. Em **um** computador **dentro** do escritório (com o agente instalado), rode:
   ```
   tailscale up --login-server https://headscale.suaempresa.com.br --advertise-routes=192.168.1.0/24
   ```
   (troque `192.168.1.0/24` pela rede do seu escritório)
   - Se esse computador for **Linux**, antes habilite o encaminhamento de pacotes:
     `echo 'net.ipv4.ip_forward=1' | sudo tee /etc/sysctl.d/99-tailscale.conf && sudo sysctl -p /etc/sysctl.d/99-tailscale.conf`
2. No painel: menu **Rotas e saída** → aba **Sub-redes** → **aprove** a rota. Até você aprovar, ela aparece só como *anunciada* e não funciona.
3. Nos aparelhos que **vão usar** a rota: no Windows ela vale sozinha; em **Linux**, conecte com `--accept-routes` (`tailscale up --login-server … --accept-routes`).

**Deu certo quando…** a rota aparece como aprovada e em uso no painel. Depois, os outros aparelhos alcançam o IP do escritório (ex.: `192.168.1.50`).

---

## 9. Dia a dia

| Quero… | Onde |
|---|---|
| Ver quem está online | **Dispositivos** |
| Tirar alguém da rede | **Dispositivos** → clique no aparelho → **Remover dispositivo** |
| Dar mais um acesso ao painel a um colega | **Acesso ao painel** → **＋ Novo usuário** (perfil: Administrador, Operador ou Leitor) |
| Ver quem mudou o quê | **Auditoria** |
| Trocar a senha de alguém do painel | **Acesso ao painel** → **Nova senha** |

**Perfis do painel:** *Administrador* faz tudo, inclusive criar usuários; *Operador* altera a rede; *Leitor* só consulta.

---

## 10. Esqueci a senha do painel

- Na tela de login, clique em **Esqueceu a senha?** e siga o que está escrito.
- Se **outro Administrador** existe: ele entra em **Acesso ao painel** e usa **Nova senha** no seu usuário.
- Se você é **o único** Administrador, no servidor:
  ```
  printf 'NOVA-SENHA-LONGA-AQUI' | sudo headscale-gui-admin set-password --user SEU-USUARIO
  ```
- **Perdi o celular do código:** use um **código de recuperação** na tela de verificação, ou peça a um Administrador **Redefinir 2º fator**. Sozinho, no servidor: `sudo headscale-gui-admin reset-2fa --user SEU-USUARIO`.
- **Conta bloqueada** (5 senhas erradas): espere 15 minutos.

---

## 11. Se algo der errado

| Sintoma | O que fazer |
|---|---|
| `ssh` diz "conexão recusada" | Confira se está usando o endereço certo do servidor. Se o servidor só aceita SSH pela rede privada, o agente precisa estar ligado e você deve usar o endereço `100.x.x.x` dele. |
| O navegador não abre `127.0.0.1:5164` | A janela do túnel (passo 4.1) precisa continuar **aberta**. Rode o comando de novo. |
| "Usuário ou senha inválidos" | Confira maiúsculas e minúsculas. Depois de 5 erros a conta trava por 15 minutos. |
| "Código inválido" no 2º fator | Confira a hora do celular (deve estar em horário automático). |
| `tailscale up` fica esperando | Confira se o endereço do `--login-server` abre no navegador (com cadeado). Confira o DNS e a porta 443. |
| Aparelho entrou mas não acessa outro | Faltou o **passo 7** (Controle de acesso). |
| `authkey already used` (chave já usada) | A chave é de uso único e já entrou um aparelho com ela. Gere outra em **Chaves**. |
| Chave "inválida" ou "expirada" | Gere outra em **Chaves** (elas vencem rápido de propósito). |
| Quero ver o que o servidor diz | No servidor: `sudo systemctl status headscale headscale-gui` e `sudo journalctl -u headscale -u headscale-gui -n 80` |

---

## 12. Regras de ouro

1. **Nunca** compartilhe a senha do painel nem os códigos de recuperação.
2. Chaves de pré-autorização: **validade curta** (1 hora basta) e apague as que sobraram.
3. Cada pessoa com **o próprio login** no painel. Nada de login compartilhado: a Auditoria mostra quem fez o quê.
4. Depois de testar, troque a regra "todos para todos" por regras mais fechadas.
5. Anote **onde estão** os códigos de recuperação. Sem eles e sem o celular, só alguém com acesso ao servidor consegue ajudar.

---

### Glossário rápido

- **Domínio:** o nome do endereço (`headscale.suaempresa.com.br`).
- **Servidor:** o computador na internet onde o Headscale e o painel rodam.
- **Túnel SSH:** o "cano" temporário que deixa o seu navegador alcançar o painel escondido.
- **2º fator (TOTP):** o código de 6 números do aplicativo autenticador, que muda a cada 30 segundos.
- **Sub-rede / rota:** um pedaço da rede do escritório (ex.: `192.168.1.0/24`) que você oferece à rede privada.
