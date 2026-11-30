using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Infraestrutura.Markdown;

internal sealed class EstilosLeituraMarkdown
{
    private const int Cabecalho = 1;
    private const int Link = 2;
    private const int Codigo = 4;
    private readonly EstiloTipografico[] _estilos;

    private EstilosLeituraMarkdown(EstiloTipografico estiloBase, EstiloTipografico? cabecalho,
        EstiloTipografico? link, EstiloTipografico? codigo)
    {
        _estilos = new EstiloTipografico[8];
        for (var i = 0; i < _estilos.Length; i++)
            _estilos[i] = estiloBase
                .MesclarCom((i & Cabecalho) != 0 ? cabecalho : null)
                .MesclarCom((i & Link) != 0 ? link : null)
                .MesclarCom((i & Codigo) != 0 ? codigo : null);
    }

    internal static EstilosLeituraMarkdown? Criar(PerfilTipografia perfil)
    {
        var estiloBase = perfil.ObterEstiloEfetivo(PerfilTipografia.IdCategoriaTextoComum);
        var cabecalho = perfil.ObterEstiloEfetivo(ClassificadorMarkdown.CategoriaCabecalho);
        var link = perfil.ObterEstiloEfetivo(ClassificadorMarkdown.CategoriaLink);
        var codigo = perfil.ObterEstiloEfetivo(ClassificadorMarkdown.CategoriaCodigo);
        return estiloBase is null && cabecalho is null && link is null && codigo is null
            ? null
            : new EstilosLeituraMarkdown(estiloBase ?? EstiloTipografico.Vazio, cabecalho, link, codigo);
    }

    internal EstiloTipografico Obter(bool cabecalho, bool link, bool codigo) =>
        _estilos[(cabecalho ? Cabecalho : 0) | (link ? Link : 0) | (codigo ? Codigo : 0)];
}
