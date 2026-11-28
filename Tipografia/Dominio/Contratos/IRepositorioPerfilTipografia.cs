using System.Threading;
using System.Threading.Tasks;
using MaestriniDev.Tipografia.Dominio.Entidades;

namespace MaestriniDev.Tipografia.Dominio.Contratos;

/// <summary>
/// Contrato de repositório (DDD) para persistência e recuperação de perfis de tipografia.
/// </summary>
public interface IRepositorioPerfilTipografia
{
    Task<PerfilTipografia?> CarregarAsync(string caminhoArquivo, CancellationToken cancelamento = default);
    Task SalvarAsync(PerfilTipografia perfil, string caminhoArquivo, CancellationToken cancelamento = default);
}

