using System.Net;
using System.Text;

namespace HeadscaleGui.Auth;

/// <summary>Plain HTML for the sign-in steps. They are real form posts (a cookie cannot be issued from inside a Blazor circuit).</summary>
internal static class AuthPages
{
    private const string Style = """
        :root{color-scheme:light dark}
        *{box-sizing:border-box}
        body{margin:0;min-height:100vh;display:grid;place-items:center;font:15px/1.5 system-ui,-apple-system,Segoe UI,sans-serif;background:#0b131d;color:#e8edf3}
        main{width:min(440px,92vw);background:#121F2F;border:1px solid #2a3647;border-radius:14px;padding:28px 28px 24px;box-shadow:0 12px 40px #0006}
        .logo{display:block;width:calc(100% + 56px);max-width:none;height:auto;margin:-28px -28px 8px;border-radius:14px 14px 0 0}
        h1{font-size:20px;margin:0 0 4px}p{color:#9fb0c3;margin:6px 0 14px}
        label{display:block;margin:14px 0 6px;font-weight:600;font-size:13px}
        input[type=text],input[type=password]{width:100%;padding:11px 12px;border-radius:8px;border:1px solid #33425a;background:#0f1722;color:inherit;font:inherit}
        input:focus{outline:2px solid #4c9aff;border-color:#4c9aff}
        button,.btn{display:inline-block;margin-top:18px;width:100%;padding:11px 14px;border:0;border-radius:8px;background:#2f7de1;color:#fff;font:inherit;font-weight:600;cursor:pointer;text-align:center;text-decoration:none}
        .error{background:#4a1d24;border:1px solid #8a3a45;color:#ffd5da;padding:10px 12px;border-radius:8px;margin:12px 0}
        .note{font-size:13px;color:#9fb0c3}code,.key{font-family:ui-monospace,Consolas,monospace}
        .key{display:block;background:#0f1722;border:1px dashed #33425a;border-radius:8px;padding:10px;word-break:break-all;margin:8px 0;letter-spacing:.08em}
        .qr{background:#fff;padding:10px;border-radius:8px;width:max-content;margin:10px auto}.qr svg{display:block;width:180px;height:180px}
        ol.codes{columns:2;font-family:ui-monospace,Consolas,monospace;padding-left:22px}
        a.link{color:#7ab4ff;font-size:13px}
        """;

    public static string Page(string title, string body) => $"""
        <!DOCTYPE html><html lang="pt-BR"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
        <meta name="robots" content="noindex"><title>{E(title)} · Headscale</title><style>{Style}</style></head>
        <body><main><img class="logo" src="/smartdev-logo-login.jpeg" alt="Smart Dev Business — Headscale Administration Center" width="1100" height="414">{body}</main></body></html>
        """;

    public static string E(string? value) => WebUtility.HtmlEncode(value ?? "");

    public static string Login(string token, string field, string? error, string? returnUrl, string? notice = null) => Page("Entrar", $"""
        <h1>Entrar</h1><p>Use seu usuário e senha para administrar a rede.</p>
        {Banner(error, notice)}
        <form method="post" action="/auth/login" autocomplete="on">
          <input type="hidden" name="{E(field)}" value="{E(token)}"><input type="hidden" name="returnUrl" value="{E(returnUrl)}">
          <label for="u">Usuário</label><input id="u" name="username" type="text" autocomplete="username" autofocus required maxlength="256">
          <label for="p">Senha</label><input id="p" name="password" type="password" autocomplete="current-password" required maxlength="256">
          <button type="submit">Entrar</button>
        </form>
        <p class="note" style="margin-top:18px"><a class="link" href="/login/forgot">Esqueceu a senha?</a></p>
        """);

    public static string Forgot() => Page("Esqueceu a senha?", """
        <h1>Esqueceu a senha?</h1>
        <p>Este painel não envia e-mail, então a senha não é redefinida por link. É de propósito: quem controla uma caixa de e-mail não ganha acesso à rede.</p>
        <p><b>Peça a um Administrador do painel</b> para abrir <i>Configurações → Acesso ao painel</i> e usar <i>Nova senha</i> no seu usuário.</p>
        <p>Se você é o único Administrador, entre no servidor como root e execute:</p>
        <p><code>printf 'NOVA-SENHA' | headscale-gui-admin set-password --user SEU-USUARIO</code></p>
        <p class="note">Se também perdeu o aplicativo autenticador, use um código de recuperação na tela de verificação, ou peça <i>Redefinir 2º fator</i>.</p>
        <a class="link" href="/login">Voltar</a>
        """);

    public static string TwoFactor(string token, string field, string? error) => Page("Verificação em duas etapas", $"""
        <h1>Verificação em duas etapas</h1><p>Digite o código de 6 dígitos do seu aplicativo autenticador.</p>
        {Banner(error)}
        <form method="post" action="/auth/2fa">
          <input type="hidden" name="{E(field)}" value="{E(token)}">
          <label for="c">Código</label><input id="c" name="code" type="text" inputmode="numeric" autocomplete="one-time-code" autofocus required maxlength="12">
          <button type="submit">Verificar</button>
        </form>
        <form method="post" action="/auth/2fa-recovery">
          <input type="hidden" name="{E(field)}" value="{E(token)}">
          <p class="note" style="margin-top:20px">Perdeu o aparelho? Use um código de recuperação.</p>
          <label for="r">Código de recuperação</label><input id="r" name="code" type="text" autocomplete="off" required maxlength="40">
          <button type="submit" style="background:#3b4a60">Usar código de recuperação</button>
        </form>
        """);

    public static string Enroll(string token, string field, string ticket, string sharedKey, string qrSvg, string? error) => Page("Ativar segundo fator", $"""
        <h1>Ative o segundo fator</h1>
        <p>Para proteger o painel, o acesso exige um código do seu aplicativo autenticador (Microsoft Authenticator, Google Authenticator, Authy…).</p>
        {Banner(error)}
        <div class="qr">{qrSvg}</div>
        <p class="note">Sem câmera? Digite esta chave no aplicativo:</p><span class="key">{E(sharedKey)}</span>
        <form method="post" action="/auth/enroll">
          <input type="hidden" name="{E(field)}" value="{E(token)}"><input type="hidden" name="ticket" value="{E(ticket)}">
          <label for="c">Código mostrado no aplicativo</label><input id="c" name="code" type="text" inputmode="numeric" autocomplete="one-time-code" autofocus required maxlength="12">
          <button type="submit">Confirmar e entrar</button>
        </form>
        """);

    public static string RecoveryCodes(IEnumerable<string> codes) => Page("Códigos de recuperação", $"""
        <h1>Guarde seus códigos de recuperação</h1>
        <p>Se perder o aparelho, cada código abaixo entra <b>uma vez</b> no lugar do código do aplicativo. Eles não serão mostrados de novo. Guarde num gerenciador de senhas ou impresso, em local seguro.</p>
        <ol class="codes">{string.Concat(codes.Select(c => $"<li>{E(c)}</li>"))}</ol>
        <a class="btn" href="/">Já guardei, continuar</a>
        """);

    public static string RecoveryKeptElsewhere() => Page("Segundo fator ativado", $"""
        <h1>Segundo fator ativado</h1>
        <p>Os códigos de recuperação desta conta foram guardados no cofre separado durante a instalação. Peça-os a quem administra o servidor se perder o aparelho.</p>
        <a class="btn" href="/">Continuar</a>
        """);

    private static string Banner(string? error, string? notice = null)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrEmpty(error)) sb.Append($"<div class=\"error\" role=\"alert\">{E(error)}</div>");
        if (!string.IsNullOrEmpty(notice)) sb.Append($"<p class=\"note\">{E(notice)}</p>");
        return sb.ToString();
    }
}
