using System.Diagnostics;
using System.Text.Json;
using Tosco.Core;
using Tosco.Core.Apps;
using Tosco.Core.Backup;
using Tosco.Core.Engine;
using Tosco.Core.Hardware;
using Tosco.Core.Models;
using Tosco.Core.Profiles;

namespace Tosco.Tests;

/// <summary>v1.4.2: endurecimento (perfil importado hostil, backup/registro corrompidos, resolução de executáveis, timeout) e revert de ponta a ponta.</summary>
[Collection("Loc")]
public class Fase10Tests
{
    private static ToscoService Svc(TestHive h, params TweakDefinition[] t) =>
        new(t, new HardwareProfile { WindowsBuild = 26100 }, h.Reg, h.Runner, h.NewBackup());

    private static TweakDefinition Simples(TestHive h, string id = "a") =>
        h.Tweak(id, new[] { h.Reg_("A", "dword", 1) }, new[] { h.Reg_("A", "dword", 0, ausente: true) });

    // ------------------------------------------------------------ perfil importado
    [Theory]
    [InlineData("{\"aplicar\":null}")]
    [InlineData("{\"aplicar\":[null,\"\",\"   \"]}")]
    [InlineData("{\"nome\":\"x\",\"aplicar\":[],\"reverter\":null}")]
    [InlineData("[]")]
    [InlineData("null")]
    public void Importar_JsonHostilOuVazio_LancaInvalidDataSemNullReference(string json)
    {
        using var h = new TestHive();
        var svc = Svc(h, Simples(h));
        Assert.Throws<InvalidDataException>(() => svc.Perfis.Importar(json));
    }

    [Fact]
    public void Importar_IdsNulosOuGigantes_SaoDescartados_ENomeEhLimpoETruncado()
    {
        using var h = new TestHive();
        var svc = Svc(h, Simples(h));
        var nomeLongo = new string('N', 5000) + "\u0007";
        var gigante = new string('x', 500);
        var json = JsonSerializer.Serialize(new { nome = nomeLongo, descricao = "d\r\nlinha", aplicar = new object?[] { "a", null, gigante, "", "A" } });
        var imp = svc.Perfis.Importar(json);
        Assert.Equal(new[] { "a" }, imp.Validos);
        Assert.Empty(imp.Desconhecidos);
        Assert.True(imp.Nome.Length <= 200);
        Assert.DoesNotContain('\u0007', imp.Nome);
        Assert.DoesNotContain('\n', imp.Descricao);
    }

    [Fact]
    public void Importar_AcimaDoLimiteDeTamanho_Recusa()
    {
        using var h = new TestHive();
        var svc = Svc(h, Simples(h));
        var enorme = "{\"aplicar\":[\"" + new string('a', 1_000_001) + "\"]}";
        Assert.Throws<InvalidDataException>(() => svc.Perfis.Importar(enorme));
    }

    [Fact]
    public void Carregar_ArquivoGrandeOuComListasNulas_NaoVazaExcecaoInesperada()
    {
        using var h = new TestHive();
        var svc = Svc(h, Simples(h));
        var f = Path.Combine(h.Dir, "p.json");
        File.WriteAllText(f, "{\"nome\":\"p\",\"aplicar\":null,\"reverter\":null}");
        Assert.Throws<InvalidDataException>(() => svc.Perfis.Carregar(f));
        File.WriteAllText(f, "{\"aplicar\":[\"a\"],\"reverter\":null}");
        var p = svc.Perfis.Carregar(f);
        Assert.Equal(new[] { "a" }, p.Aplicar);
        Assert.Empty(p.Reverter);
        File.WriteAllText(f, "{\"aplicar\":[\"" + new string('a', 1_000_001) + "\"]}");
        Assert.Throws<InvalidDataException>(() => svc.Perfis.Carregar(f));
    }

    [Fact]
    public void Perfil_ComIdDesconhecido_NaoAplicaNada()
    {
        using var h = new TestHive();
        var svc = Svc(h, Simples(h));
        var r = svc.Perfis.Aplicar(new PerfilDefinicao { Nome = "x", Aplicar = { "a", "inexistente" } });
        Assert.False(r.Ok);
        Assert.Equal(0, r.Aplicados);
        Assert.False(h.Reg.KeyExists("HKCU", h.Path));
    }

    // ------------------------------------------------------------ aplicar -> reverter -> restaurar fábrica
    [Fact]
    public void AplicarReverter_VoltaAoValorOriginal_ERestauraFabricaLimpaOBackup()
    {
        using var h = new TestHive();
        var t = Simples(h);
        var svc = Svc(h, t);
        Assert.True(svc.AplicarTipado("a", true).Resultado.Ok);
        Assert.Equal(TweakState.Ativo, svc.Estado(t));
        Assert.True(svc.ReverterTipado(t).Ok);
        Assert.Equal(TweakState.Inativo, svc.Estado(t));
        Assert.True(svc.AplicarTipado("a", true).Resultado.Ok);
        var f = svc.RestaurarFabricaTipado();
        Assert.Empty(f.Erros);
        Assert.Equal(TweakState.Inativo, svc.Estado(t));
        Assert.Equal(0, new BackupStore(h.BackupPath).Count);
    }

    // ------------------------------------------------------------ backup / registro de apps corrompidos
    [Fact]
    public void Backup_EntradasNulas_CarregaVazio_ECorrompido_PreservaOArquivo()
    {
        using var h = new TestHive();
        Directory.CreateDirectory(Path.GetDirectoryName(h.BackupPath)!);
        File.WriteAllText(h.BackupPath, "{\"versao\":1,\"entradas\":null}");
        Assert.Equal(0, new BackupStore(h.BackupPath).Count);

        const string lixo = "{ isto nao e json";
        File.WriteAllText(h.BackupPath, lixo);
        Assert.Throws<InvalidDataException>(() => new BackupStore(h.BackupPath));
        Assert.Equal(lixo, File.ReadAllText(h.BackupPath)); // nunca sobrescreve um backup corrompido
    }

    private sealed class FonteVazia : IAppxSource
    {
        public IReadOnlyList<AppInstalado> Listar() => new List<AppInstalado>();
        public AppOperacao Remover(string pacoteCompleto) => new(true, "");
        public AppOperacao Reinstalar(string local) => new(true, "");
    }

    [Fact]
    public void RegistroDeApps_Corrompido_GeraCopiaDeSeguranca()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ToscoApps_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var reg = Path.Combine(dir, "apps.json");
        try
        {
            File.WriteAllText(reg, "{{{ corrompido");
            var cat = AppsCatalogo.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "apps.json")));
            var svc = new AppsService(new FonteVazia(), cat, reg);
            Assert.Empty(svc.Removidos());
            Assert.Equal("{{{ corrompido", File.ReadAllText(reg + ".corrompido"));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // ------------------------------------------------------------ executor de processos
    [Fact]
    public void ResolverExecutavel_FerramentasDoWindowsApontamParaSystem32()
    {
        var sys = Environment.SystemDirectory;
        Assert.Equal(Path.Combine(sys, "powercfg.exe"), ProcessCommandRunner.ResolverExecutavel("powercfg"));
        Assert.Equal(Path.Combine(sys, "schtasks.exe"), ProcessCommandRunner.ResolverExecutavel("schtasks"));
        Assert.Equal(Path.Combine(sys, "WindowsPowerShell", "v1.0", "powershell.exe"), ProcessCommandRunner.ResolverExecutavel("powershell.exe"));
        // caminho explícito e programa inexistente ficam como estão
        Assert.Equal(@"C:\x\y.exe", ProcessCommandRunner.ResolverExecutavel(@"C:\x\y.exe"));
        Assert.Equal("nao_existe_tosco", ProcessCommandRunner.ResolverExecutavel("nao_existe_tosco"));
    }

    [Fact]
    public void ProcessCommandRunner_Timeout_NaoTravaEMataOProcesso()
    {
        var sw = Stopwatch.StartNew();
        var r = new ProcessCommandRunner(1000).Run("ping", "-n 30 127.0.0.1");
        sw.Stop();
        Assert.Equal(-1, r.ExitCode);
        Assert.Equal("timeout", r.StdErr);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), sw.Elapsed.ToString());
    }

    [Fact]
    public void ProcessCommandRunner_CapturaSaidaEExitCode()
    {
        var r = new ProcessCommandRunner().Run("cmd.exe", "/c echo ola");
        Assert.True(r.Ok);
        Assert.Contains("ola", r.StdOut);
    }
}
