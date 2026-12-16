namespace MaestriniDev.Nucleo.Olho;

internal interface IRastreadorMao
{
    // O quadro pertence à operação e fica disponível até a conclusão da tarefa retornada.
    ValueTask<AmostraRastreamento> RastrearAsync(QuadroCamera quadro, CancellationToken cancelamento);
}
