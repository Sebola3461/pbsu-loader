using System.Collections.Generic;
using System.Linq;

namespace Extra.Format
{
    internal enum DiagnosticLevel { Hint, Warning, Error }

    /// <summary>A mensagem é para o criador, em português.</summary>
    internal sealed class Diagnostic
    {
        internal DiagnosticLevel Level;
        internal string File;
        internal int Line;          // 1-based; 0 = arquivo inteiro
        internal string Message;
        internal string Suggestion; // pode ser null

        internal Diagnostic(DiagnosticLevel level, string file, int line, string message, string suggestion = null)
        {
            Level = level; File = file; Line = line; Message = message; Suggestion = suggestion;
        }

        internal string LevelText => Level switch { DiagnosticLevel.Error => "erro", DiagnosticLevel.Warning => "aviso", _ => "dica" };

        public override string ToString()
        {
            var where = Line > 0 ? $"{File}, linha {Line}" : File;
            return $"{LevelText}: {where}: {Message}" + (string.IsNullOrEmpty(Suggestion) ? "" : $" {Suggestion}");
        }
    }

    internal sealed class DiagnosticList : List<Diagnostic>
    {
        internal bool HasErrors => this.Any(d => d.Level == DiagnosticLevel.Error);
        internal void Error(string file, int line, string message, string suggestion = null) => Add(new Diagnostic(DiagnosticLevel.Error, file, line, message, suggestion));
        internal void Warning(string file, int line, string message, string suggestion = null) => Add(new Diagnostic(DiagnosticLevel.Warning, file, line, message, suggestion));
        internal void Hint(string file, int line, string message, string suggestion = null) => Add(new Diagnostic(DiagnosticLevel.Hint, file, line, message, suggestion));
        internal IEnumerable<Diagnostic> Sorted() => this.OrderByDescending(d => d.Level).ThenBy(d => d.File).ThenBy(d => d.Line);
    }
}
