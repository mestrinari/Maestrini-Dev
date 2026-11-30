using System.Collections.Generic;
using MaestriniDev.Tipografia.Dominio.Entidades;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;

namespace MaestriniDev.Tipografia.Dominio.Catalogo;

internal static class CategoriasLexicas
{
    internal const string Comentarios = "Comentários";
    internal const string Strings = "Strings";
    internal const string Numeros = "Números";
    internal const string PalavrasChave = "Palavras-chave";
    internal const string Operadores = "Operadores";
    internal const string Tipos = "Tipos e classes";
    internal const string Membros = "Propriedades e métodos";

    internal static IEnumerable<DefinicaoCategoria> Criar(OrigemClassificacao origem, params string[] categorias)
    {
        foreach (var categoria in categorias)
        {
            var grupo = categoria switch
            {
                Comentarios => GrupoCategoria.Comentarios,
                Strings or Numeros => GrupoCategoria.Literais,
                PalavrasChave => GrupoCategoria.PalavrasChave,
                Operadores => GrupoCategoria.OperadoresEPontuacao,
                Tipos => GrupoCategoria.TiposEDeclaracoes,
                Membros => GrupoCategoria.MembrosEVariaveis,
                _ => GrupoCategoria.Personalizado
            };
            yield return new(categoria, categoria, grupo, origem: origem);
        }
    }
}
