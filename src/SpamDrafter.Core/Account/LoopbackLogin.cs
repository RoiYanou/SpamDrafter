using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace SpamDrafter.Core.Account;

/// <summary>
/// Attend, sur ce PC seulement (127.0.0.1), le retour du navigateur après la connexion Steam.
/// Le « vérificateur » ne quitte jamais l'application : le serveur n'en connaît que l'empreinte (le « défi »),
/// si bien qu'un autre programme qui verrait passer le code ne pourrait rien en faire.
/// </summary>
public sealed class LoopbackLogin : IDisposable
{
    private readonly HttpListener _listener = new();

    public LoopbackLogin()
    {
        State = Random(16);
        Verifier = Random(32);
        Challenge = Base64Url(SHA256.HashData(Encoding.UTF8.GetBytes(Verifier)));
        // Port libre choisi par Windows, puis écoute HTTP sur ce port.
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        Port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
        _listener.Start();
    }

    public string State { get; }
    public string Verifier { get; }
    public string Challenge { get; }
    public int Port { get; }

    /// <summary>Attend le retour du navigateur ; renvoie le code, ou null si le retour est invalide.</summary>
    public async Task<string?> WaitForCodeAsync(CancellationToken ct)
    {
        using var reg = ct.Register(() => { try { _listener.Stop(); } catch (ObjectDisposedException) { } });
        while (true)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync().ConfigureAwait(false); }
            catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
            if (ctx.Request.Url?.AbsolutePath != "/retour") { ctx.Response.StatusCode = 404; ctx.Response.Close(); continue; }
            var code = ctx.Request.QueryString["code"];
            bool ok = ctx.Request.QueryString["etat"] == State && !string.IsNullOrEmpty(code);
            Answer(ctx, ok ? "Connexion terminée : tu peux fermer cette page et revenir dans SpamDrafter."
                           : "Cette connexion n'a pas pu être vérifiée. Recommence depuis SpamDrafter.");
            return ok ? code : null;
        }
    }

    private static void Answer(HttpListenerContext ctx, string message)
    {
        var html = "<!DOCTYPE html><html lang=\"fr\"><head><meta charset=\"utf-8\"><title>SpamDrafter</title></head>" +
                   "<body style=\"font-family:sans-serif;background:#1b1340;color:#fff;text-align:center;padding-top:15vh\">" +
                   $"<h1>SpamDrafter</h1><p>{message}</p></body></html>";
        var bytes = Encoding.UTF8.GetBytes(html);
        ctx.Response.ContentType = "text/html; charset=utf-8";
        ctx.Response.ContentLength64 = bytes.Length;
        ctx.Response.OutputStream.Write(bytes);
        ctx.Response.Close();
    }

    public void Dispose()
    {
        try { _listener.Close(); } catch (ObjectDisposedException) { }
    }

    private static string Random(int bytes) => Base64Url(RandomNumberGenerator.GetBytes(bytes));
    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
