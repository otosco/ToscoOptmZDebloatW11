using System.Diagnostics;
using System.Text;

namespace Tosco.Core.Engine;

public sealed record CommandResult(int ExitCode, string StdOut, string StdErr)
{
    public bool Ok => ExitCode == 0;
}

/// <summary>Abstração para bcdedit/powercfg/netsh (permite fakes nos testes).</summary>
public interface ICommandRunner
{
    CommandResult Run(string exe, string args);
}

public sealed class ProcessCommandRunner : ICommandRunner
{
    private readonly int _timeoutMs;
    public ProcessCommandRunner(int timeoutMs = 30_000) => _timeoutMs = timeoutMs;

    /// <summary>
    /// Ferramentas do próprio Windows são sempre resolvidas em %WINDIR%\System32 (o app roda como administrador:
    /// nunca deixar um bcdedit.exe/powershell.exe plantado na pasta do executável ou no diretório atual ser executado).
    /// </summary>
    public static string ResolverExecutavel(string exe)
    {
        if (string.IsNullOrWhiteSpace(exe) || exe.IndexOfAny(new[] { '\\', '/' }) >= 0) return exe;
        var nome = exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe : exe + ".exe";
        try
        {
            var sys = Environment.SystemDirectory;
            var candidato = nome.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(sys, "WindowsPowerShell", "v1.0", nome)
                : Path.Combine(sys, nome);
            return File.Exists(candidato) ? candidato : exe;
        }
        catch { return exe; }
    }

    public CommandResult Run(string exe, string args)
    {
        var psi = new ProcessStartInfo(ResolverExecutavel(exe), args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Falha ao iniciar " + exe);
        // Ambos os fluxos são lidos de forma assíncrona: ler stdout de forma síncrona antes do WaitForExit
        // impediria o timeout de funcionar (um processo travado com o pipe aberto bloquearia para sempre).
        var errTask = p.StandardError.ReadToEndAsync();
        var outTask = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(_timeoutMs))
        {
            try { p.Kill(true); } catch { /* já encerrou */ }
            string parcial = "";
            try { if (outTask.Wait(2000)) parcial = outTask.Result; } catch { /* ignorar */ }
            return new CommandResult(-1, parcial, "timeout");
        }
        p.WaitForExit(); // garante o esvaziamento dos fluxos redirecionados
        return new CommandResult(p.ExitCode, outTask.GetAwaiter().GetResult(), errTask.GetAwaiter().GetResult());
    }
}
