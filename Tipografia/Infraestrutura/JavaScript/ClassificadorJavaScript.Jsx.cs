using System;
using System.Collections.Generic;
using System.Threading;
using MaestriniDev.Tipografia.Dominio.Catalogo;
using MaestriniDev.Tipografia.Dominio.Enumeracoes;
using MaestriniDev.Tipografia.Dominio.ObjetosValor;

namespace MaestriniDev.Tipografia.Infraestrutura.JavaScript;

internal sealed partial class ClassificadorJavaScript
{
    public const string CategoriaTag = "Tags JSX";
    public const string CategoriaAtributo = "Atributos JSX";

    private enum Contexto { Codigo, TagInicial, TagFinal, Filhos, Template }

    private sealed class LeitorJsx(bool typescript, List<TrechoClassificado> trechos, List<RegiaoSintatica> regioes)
    {
        private readonly Stack<Contexto> _retornos = new();

        public Contexto Modo { get; private set; }

        public void Retomar(Contexto contexto) => Modo = contexto;

        public bool TentarAbrir(string texto, int inicio, CancellationToken cancelamento, out int fim)
        {
            fim = inicio + 1;
            if (fim >= texto.Length) return false;
            if (texto[fim] == '>')
            {
                _retornos.Push(Modo);
                Modo = Contexto.Filhos;
                Registrar(CategoriaTag, inicio, ++fim);
                return true;
            }
            if (!IniciaNome(texto[fim])) return false;

            fim = LerNome(texto, fim + 1);
            if (typescript && Modo == Contexto.Codigo && PareceParametroTipo(texto, inicio, fim, cancelamento))
                return false;

            _retornos.Push(Modo);
            Modo = Contexto.TagInicial;
            Registrar(CategoriaTag, inicio, fim);
            return true;
        }

        public int Avancar(string texto, int inicio, CancellationToken cancelamento, out bool expressao)
        {
            expressao = texto[inicio] == '{';
            if (expressao)
            {
                Modo = Contexto.Codigo;
                return inicio + 1;
            }

            return Modo == Contexto.Filhos
                ? LerFilhos(texto, inicio, cancelamento)
                : LerTag(texto, inicio, cancelamento);
        }

        private int LerFilhos(string texto, int inicio, CancellationToken cancelamento)
        {
            if (texto[inicio] == '<')
            {
                if (TentarAbrir(texto, inicio, cancelamento, out var fim)) return fim;
                var nome = inicio + 2;
                if (nome < texto.Length && texto[inicio + 1] == '/')
                {
                    if (texto[nome] == '>')
                    {
                        Registrar(CategoriaTag, inicio, nome + 1);
                        FecharElemento();
                        return nome + 1;
                    }
                    if (IniciaNome(texto[nome]))
                    {
                        fim = LerNome(texto, nome + 1);
                        Registrar(CategoriaTag, inicio, fim);
                        Modo = Contexto.TagFinal;
                        return fim;
                    }
                }
            }

            var tamanho = texto.AsSpan(inicio + 1).IndexOfAny('<', '{');
            var fimTexto = tamanho < 0 ? texto.Length : inicio + 1 + tamanho;
            if (!texto.AsSpan(inicio, fimTexto - inicio).Trim().IsEmpty)
                RegistrarLiteral(inicio, fimTexto);
            return fimTexto;
        }

        private int LerTag(string texto, int inicio, CancellationToken cancelamento)
        {
            var caractere = texto[inicio];
            if (caractere == '>')
            {
                if (Modo == Contexto.TagFinal) FecharElemento();
                else Modo = Contexto.Filhos;
                return inicio + 1;
            }
            if (caractere == '/' && inicio + 1 < texto.Length && texto[inicio + 1] == '>')
            {
                FecharElemento();
                return inicio + 2;
            }
            if (caractere is '"' or '\'')
            {
                var fechamento = texto.IndexOf(caractere, inicio + 1);
                var fim = fechamento < 0 ? texto.Length : fechamento + 1;
                RegistrarLiteral(inicio, fim);
                return fim;
            }
            if (typescript && caractere == '<' && Modo == Contexto.TagInicial)
                return LerArgumentosTipo(texto, inicio, cancelamento);
            if (!IniciaNome(caractere)) return inicio + 1;

            var fimNome = LerNome(texto, inicio + 1);
            if (Modo == Contexto.TagInicial) Registrar(CategoriaAtributo, inicio, fimNome);
            return fimNome;
        }

        private static int LerArgumentosTipo(string texto, int inicio, CancellationToken cancelamento)
        {
            // Em <Componente<Tipo<T>> />, os primeiros dois '>' fecham tipos.
            // O '=>' e os '>' dentro de strings ou comentários pertencem aos argumentos.
            var nivel = 1;
            var posicao = inicio + 1;
            while (posicao < texto.Length)
            {
                cancelamento.ThrowIfCancellationRequested();
                var token = Tokens.Match(texto, posicao);
                if (!token.Success) return texto.Length;
                posicao = token.Index + token.Length;
                if (token.Value == "<<") nivel += 2;
                else if (token.Value == "<") nivel++;
                else if (texto[token.Index] == '>')
                {
                    if (token.Length >= nivel) return token.Index + nivel;
                    nivel -= token.Length;
                }
            }
            return posicao;
        }

        private static bool PareceParametroTipo(string texto, int inicio, int posicao, CancellationToken cancelamento)
        {
            while (posicao < texto.Length && char.IsWhiteSpace(texto[posicao])) posicao++;
            if (posicao < texto.Length && texto[posicao] == ',') return true;

            const string extends = "extends";
            var temRestricao = texto.AsSpan(posicao).StartsWith(extends, StringComparison.Ordinal)
                && posicao + extends.Length < texto.Length && char.IsWhiteSpace(texto[posicao + extends.Length]);
            var temModificadorConst = posicao > inicio + 6 && texto.AsSpan(inicio + 1, 5).SequenceEqual("const")
                && char.IsWhiteSpace(texto[inicio + 6]) && posicao < texto.Length && IniciaNome(texto[posicao]);
            if (!temRestricao && !temModificadorConst) return false;

            var fim = LerArgumentosTipo(texto, inicio, cancelamento);
            return fim < texto.Length && texto[fim - 1] == '>' && texto[fim - 2] != '/'
                && SeguidoPorAberturaDeChamada(texto, fim);
        }

        private static bool IniciaNome(char caractere) => char.IsLetter(caractere) || caractere is '_' or '$';

        private static int LerNome(string texto, int posicao)
        {
            while (posicao < texto.Length && (IniciaNome(texto[posicao]) || char.IsDigit(texto[posicao])
                || texto[posicao] is ':' or '-' or '.'))
                posicao++;
            return posicao;
        }

        private void FecharElemento() => Modo = _retornos.Pop();

        private void Registrar(string categoria, int inicio, int fim) =>
            trechos.Add(new(categoria, IntervaloTexto.PorLimites(inicio, fim), OrigemClassificacao.JavaScriptLexico));

        private void RegistrarLiteral(int inicio, int fim)
        {
            Registrar(CategoriasLexicas.Strings, inicio, fim);
            regioes.Add(new(IntervaloTexto.PorLimites(inicio, fim), RegiaoCodigo.TextoLiteral));
        }
    }
}
