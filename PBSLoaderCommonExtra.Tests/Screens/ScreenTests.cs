using System;
using System.IO;
using System.Linq;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Interaction;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.Screens;
using PBSLoaderCommonExtra.Core.State;
using PBSLoaderCommonExtra.Tests.Manifest;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Screens;

public class ScreenTests
{
    static readonly Rgba Red = new(255, 0, 0);
    static readonly Rgba Black = new(0, 0, 0);

    static Rgba Pixel(ScreenCanvas canvas, int x, int y)
    {
        int i = (y * canvas.Width + x) * 4;
        return new Rgba(canvas.Pixels[i], canvas.Pixels[i + 1], canvas.Pixels[i + 2], canvas.Pixels[i + 3]);
    }

    static StateRegistry Registry() => StateRegistry.Create(new[]
    {
        ValueDefinition.Flag("painel.chave", ValueOrigin.Package),
        ValueDefinition.Number("painel.km", ValueOrigin.Package, "km", 0, 0, 100),
    });

    static (ScreenScript Script, ScreenCanvas Canvas, StateRegistry Registry) Script(string code)
    {
        var canvas = new ScreenCanvas(64, 32);
        StateRegistry registry = Registry();
        return (new ScreenScript("t.lua", code, canvas, registry), canvas, registry);
    }

    [Theory]
    [InlineData("#FF0000", 255, 0, 0, 255)]
    [InlineData("#11223344", 0x11, 0x22, 0x33, 0x44)]
    public void ColorsAreParsed(string text, int r, int g, int b, int a) =>
        Assert.Equal(new Rgba((byte)r, (byte)g, (byte)b, (byte)a), Rgba.Parse(text));

    [Theory]
    [InlineData(null)]
    [InlineData("FF0000")]
    [InlineData("#FF00")]
    [InlineData("#GG0000")]
    public void InvalidColorsAreNull(string? text) => Assert.Null(Rgba.Parse(text));

    [Theory]
    [InlineData(0, 10)]
    [InlineData(10, 0)]
    [InlineData(1025, 10)]
    [InlineData(10, 1025)]
    public void CanvasRejectsBadSizes(int width, int height) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScreenCanvas(width, height));

    [Fact]
    public void RectanglesAreClippedAtTheEdges()
    {
        var canvas = new ScreenCanvas(8, 4);
        canvas.Clear(Black);
        canvas.FillRect(-5, -5, 7, 7, Red);
        canvas.FillRect(6, 2, int.MaxValue, 10, Red);

        Assert.Equal(Red, Pixel(canvas, 1, 1));
        Assert.Equal(Black, Pixel(canvas, 2, 2));
        Assert.Equal(Red, Pixel(canvas, 7, 3));
        Assert.Equal(Black, Pixel(canvas, 5, 3));
    }

    [Fact]
    public void BarFillsTheFractionFromTheLeft()
    {
        var canvas = new ScreenCanvas(10, 2);
        canvas.Bar(0, 0, 10, 2, 0.3, Red, Black);
        Assert.Equal(Red, Pixel(canvas, 2, 0));
        Assert.Equal(Black, Pixel(canvas, 3, 0));

        canvas.Bar(0, 0, 10, 2, double.NaN, Red, Black);
        Assert.Equal(Black, Pixel(canvas, 0, 0));
        canvas.Bar(0, 0, 10, 2, 5, Red, Black);
        Assert.Equal(Red, Pixel(canvas, 9, 1));
    }

    [Fact]
    public void TextDrawsGlyphsFoldsAccentsAndBreaksLines()
    {
        var canvas = new ScreenCanvas(40, 30);
        canvas.Clear(Black);

        int width = canvas.Text(0, 0, "ã\nI", 1, Red);

        Assert.Equal(6, width);
        Assert.Equal(Red, Pixel(canvas, 1, 0));
        Assert.Equal(Black, Pixel(canvas, 0, 0));
        Assert.Equal(Red, Pixel(canvas, 2, 9));
        Assert.Equal(12 * 2, ScreenCanvas.MeasureText("ab", 2));
        Assert.Equal(6 * ScreenCanvas.MaxTextScale, ScreenCanvas.MeasureText("a", 99));
    }

    [Fact]
    public void UnknownCharactersDrawAQuestionMark()
    {
        var unknown = new ScreenCanvas(6, 7);
        var question = new ScreenCanvas(6, 7);
        unknown.Text(0, 0, "€", 0, Red);
        question.Text(0, 0, "?", 1, Red);

        Assert.Equal(question.Pixels, unknown.Pixels);
    }

    [Fact]
    public void ScriptDrawsWithTheScreenApi()
    {
        var (script, canvas, _) = Script("""
            function desenhar()
              tela.limpar("#000000")
              tela.retangulo(0, 0, 2, 2, "#FF0000")
              local l = tela.texto(10, 10, "OK", nil, "#FF0000")
              tela.barra(0, 30, tela.largura, 2, 0.5, "#FF0000", "#000000")
              assert(l == tela.medir("OK"))
            end
            """);

        Assert.True(script.Start());
        script.Draw();

        Assert.Null(script.Error);
        Assert.Equal(Red, Pixel(canvas, 1, 1));
        Assert.Equal(Red, Pixel(canvas, 31, 31));
        Assert.Equal(Black, Pixel(canvas, 32, 31));
    }

    [Fact]
    public void ScriptReadsAndChangesTheState()
    {
        var (script, _, registry) = Script("""
            function ao_evento(nome)
              if nome == "ok" and not estado.ler("painel.chave") then
                estado.mudar("painel.chave", true)
                estado.mudar("painel.km", estado.ler("painel.km") + 250)
              end
            end
            """);
        script.Start();

        script.Event("ok");

        Assert.Null(script.Error);
        Assert.True(registry.GetFlag(registry.IndexOf("painel.chave")));
        Assert.Equal(100, registry.Get(registry.IndexOf("painel.km")));
    }

    [Theory]
    [InlineData("function desenhar() estado.mudar(\"motor.temperatura_c\", 1) end", "não é do pacote")]
    [InlineData("function desenhar() estado.ler(\"nada\") end", "estado desconhecido")]
    [InlineData("function desenhar() tela.limpar(\"vermelho\") end", "cor inválida")]
    [InlineData("function desenhar() while true do end end", "instruções")]
    [InlineData("function desenhar() os.execute(\"x\") end", "nil")]
    [InlineData("function desenhar() io.open(\"x\") end", "nil")]
    [InlineData("function desenhar() error(\"falhou\") end", "falhou")]
    public void ScriptErrorsStopTheScriptAndShowOnScreen(string code, string fragment)
    {
        var (script, canvas, _) = Script(code);
        script.Start();

        script.Draw();

        Assert.Contains(fragment, script.Error);
        Assert.Equal(new Rgba(70, 0, 0), Pixel(canvas, 63, 31));
        string first = script.Error!;
        script.Draw();
        Assert.Same(first, script.Error);
    }

    [Fact]
    public void StringRepIsCapped()
    {
        var (script, _, registry) = Script("""
            function ao_evento(nome)
              local a = string.rep("ab", 3, "-")
              local b = string.rep("x", 0)
              estado.mudar("painel.km", #a + #b)
            end
            function desenhar() local s = string.rep("x", 1e9) end
            """);
        script.Start();

        script.Event("x");
        Assert.Equal(8, registry.Get(registry.IndexOf("painel.km")));
        script.Draw();
        Assert.Contains("string.rep", script.Error);
    }

    [Fact]
    public void StartErrorsAreReported()
    {
        Assert.False(Script("error(\"no corpo\")").Script.Start());
        Assert.False(Script("x = (").Script.Start());
        Assert.False(Script("while true do end").Script.Start());
    }

    [Fact]
    public void MissingFunctionsAreIgnored()
    {
        var (script, _, _) = Script("x = 1");
        Assert.True(script.Start());
        script.Draw();
        script.Event("ok");
        Assert.Null(script.Error);
    }

    [Fact]
    public void SyntaxIsChecked()
    {
        Assert.Null(ScreenScript.CheckSyntax("t.lua", "function f() end"));
        Assert.Contains("t.lua", ScreenScript.CheckSyntax("t.lua", "function f( end"));
    }

    const string ScreenToml = "\n[[tela]]\nno = \"Tela\"\nlargura_px = 128\naltura_px = 64\nscript = \"{0}\"\n";

    static ManifestReadResult ReadWithScript(string scriptPath, string? content, string extra = "")
    {
        using var folder = new PackageFolder();
        if (content is not null)
        {
            string full = Path.Combine(folder.Path, scriptPath);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }

        folder.WriteManifest(PackageFolder.ValidManifest + string.Format(ScreenToml, scriptPath) + extra);
        return PackageManifestReader.Read(folder.Path);
    }

    [Fact]
    public void ScreenSectionIsRead()
    {
        ManifestReadResult result = ReadWithScript("scripts/a.lua", "function desenhar() end",
            "\n[[botao]]\nno = \"Menu\"\nnome = \"Menu\"\ntipo = \"alternar\"\nevento = \"proximo\"\n");

        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        Assert.Equal(new ScreenSection("Tela", 128, 64, "scripts/a.lua", 10), Assert.Single(result.Manifest!.Screens!));
        Assert.Equal("proximo", Assert.Single(result.Manifest.Buttons!).Event);
    }

    [Theory]
    [InlineData("a.txt", "x = 1", "precisa ser um arquivo .lua")]
    [InlineData("../a.lua", "x = 1", "dentro da pasta do pacote")]
    [InlineData("a.lua", null, "não existe")]
    [InlineData("a.lua", "function (", "Erro de sintaxe")]
    public void InvalidScriptsAreReported(string path, string? content, string fragment)
    {
        ManifestReadResult result = ReadWithScript(path, content);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Diagnostics, d => d.Message.Contains(fragment));
    }

    [Fact]
    public void HugeScriptIsRefused()
    {
        ManifestReadResult result = ReadWithScript("a.lua", "--" + new string('x', (int)ScreenSectionsReader.MaxScriptBytes));

        Assert.Contains(result.Diagnostics, d => d.Message.Contains("passa de"));
    }

    [Fact]
    public void ScreenNodeCannotBeAButton()
    {
        ManifestReadResult result = ReadWithScript("a.lua", "x = 1", "\n[[botao]]\nno = \"Tela\"\nnome = \"X\"\ntipo = \"alternar\"\nevento = \"x\"\n");

        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.DuplicateNode);
    }
}
