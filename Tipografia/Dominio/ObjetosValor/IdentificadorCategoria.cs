using System;

namespace MaestriniDev.Tipografia.Dominio.ObjetosValor;

/// <summary>
/// Identificador único e imutável de uma categoria tipográfica (comparação sem distinção de maiúsculas/minúsculas).
/// </summary>
public readonly record struct IdentificadorCategoria
{
    public string Valor { get; }

    public IdentificadorCategoria(string valor)
    {
        if (string.IsNullOrWhiteSpace(valor))
            throw new ArgumentException("O identificador da categoria não pode ser vazio.", nameof(valor));

        Valor = valor.Trim();
    }

    public bool Equals(IdentificadorCategoria outro) =>
        string.Equals(Valor, outro.Valor, StringComparison.OrdinalIgnoreCase);

    public override int GetHashCode() =>
        StringComparer.OrdinalIgnoreCase.GetHashCode(Valor ?? string.Empty);

    public override string ToString() => Valor;

    public static implicit operator string(IdentificadorCategoria identificador) => identificador.Valor;
    public static implicit operator IdentificadorCategoria(string valor) => new(valor);
}

