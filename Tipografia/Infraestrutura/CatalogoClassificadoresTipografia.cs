using System.Collections.Generic;
using MaestriniDev.Tipografia.Dominio.Contratos;
using MaestriniDev.Tipografia.Infraestrutura.Css;
using MaestriniDev.Tipografia.Infraestrutura.JavaScript;
using MaestriniDev.Tipografia.Infraestrutura.Json;
using MaestriniDev.Tipografia.Infraestrutura.Markdown;
using MaestriniDev.Tipografia.Infraestrutura.Roslyn;

namespace MaestriniDev.Tipografia.Infraestrutura;

internal static class CatalogoClassificadoresTipografia
{
    internal static ClassificadorMarkdown Markdown { get; } = new();

    internal static IReadOnlyList<IClassificadorCodigo> SemRoslyn { get; } =
        [Markdown, new ClassificadorJson(), new ClassificadorCss(), new ClassificadorJavaScript()];

    internal static IReadOnlyList<IClassificadorCodigo> Todos { get; } =
        [new ClassificadorSintaticoRoslyn(new AnalisadorSintaticoRoslyn()), .. SemRoslyn];
}
