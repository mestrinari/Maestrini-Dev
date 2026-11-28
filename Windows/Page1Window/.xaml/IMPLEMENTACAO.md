# Editor de imagem WPF — primeira implementação

Implementação iniciada em 15/11/2026. O ponto de entrada existente foi transformado em editor nativo: `Windows/Page1Window.xaml` e `Windows/Page1Window.xaml.cs`. Os modelos e serviços auxiliares estão no mesmo code-behind, para manter a entrega no par XAML/C# solicitado. O planejamento original permanece como referência da migração completa.

## Disponível

- Área transparente, dimensões editáveis, zoom de 10% a 300%, ajuste à área e rolagem.
- Arquivos PNG/JPEG/BMP/GIF/TIFF, arraste de arquivos e clipboard. GIF/TIFF usam o primeiro quadro. Imagens entram como camadas independentes.
- Lápis, borracha com remoção de alfa sequencial, retângulo, texto multilinha, seleção e recorte.
- Movimento, oito alças, rotação livre, Shift em incrementos de 5 graus, R em 15 graus e presets.
- Propriedades do selecionado, preenchimento, opacidade, espessura, tamanho/peso do texto; frente/trás, excluir e limpar objetos.
- Recorte mínimo de 50 × 50, preservando objetos e vínculos. Mudança de tamanho da área sem escalar camadas.
- Histórico de até 50 estados com passos e vínculos, compartilhamento dos bytes das imagens e orçamento estimado de 256 MiB para reduzir retenção.
- Passos com código único, nome, descrição e cor; vinculação de elementos, recoloração, destaque e tooltip dos objetos vinculados.
- Prévia de legenda e PNG com legenda opcional, sem alças de seleção. O PNG usa as dimensões integrais; a prévia é limitada a 1600 × 1200 para reduzir custo durante interação.
- Projeto `.maimage`: ZIP com manifesto JSON e imagens deduplicadas por SHA-256. Reabertura conserva a edição. Escrita por temporário e substituição; validação de versão, dimensões, geometria, referências e integridade das imagens.
- Rascunhos por documento em `%LocalAppData%\MaestriniDev\ImageEditor\Drafts`; recuperação por seletor de arquivo.
- Confirmação local via `Result` / evento `DocumentConfirmed`, contendo PNG e projeto em bytes. Métodos `OpenLocalProject` e `AddLocalImage` para integração local.
- Captura da área de trabalho ou região selecionada por arraste, com Enter para tela inteira e Esc para cancelar. Serviço PiP já existente preservado.
- Painéis recolhíveis, reordenáveis pelo título e com altura ajustável; divisor entre canvas e propriedades.

O editor não utiliza HTTP, servidor local, WebView, autenticação ou serviços de chamados. O aplicativo hospedeiro conserva suas outras funções, que podem usar rede.

## Validação realizada

1. Build do aplicativo com zero erros e zero avisos em saída separada:

   `dotnet build "Maestrini Dev.csproj" --no-restore -p:OutputPath=bin/ImageEditorVerification/ -v minimal`

2. Testes em `Tests/ImageEditor`, sem pacotes externos de teste:

   `dotnet run --project Tests/ImageEditor/ImageEditor.Tests.csproj --no-restore -p:OutputPath=bin/Verification/`

   65 verificações: alfa e ordem da borracha; geometria e alça oposta fixa em cinco rotações; texto multilinha; undo/redo e limite de histórico; projeto e renderização idênticos após reabertura; gravação interrompida; geometria inválida; overlay em imagem de um pixel; carregamento do XAML; recorte de 50 px; preservação de vínculos; undo de recorte e expansão sem escala.

3. Janela executada em processo de teste: desenho de retângulo por arraste e Ctrl+Z confirmados visualmente e pela contagem de camadas. Não foi concluído um teste interativo de PiP: o ambiente mudou durante a alternância, portanto esse cenário permanece sem confirmação.

A compilação no diretório Debug habitual foi bloqueada posteriormente pelo executável do aplicativo em uso. O processo existente foi preservado, e a compilação final usa `bin/ImageEditorVerification`. Para executar a versão de teste isolada: `dotnet run --project Tests/ImageEditor/ImageEditor.Tests.csproj -- --interactive`.

## O que ainda falta para encerrar a paridade completa

- Seletor de janela nativa individual na captura. Nesta entrega, selecionar uma janela é feito recortando a região visível; não há captura de janela encoberta.
- Validar captura em múltiplos monitores e DPI misto, clipboard real e ida/volta de PiP. A captura de desktop acima de 16 megapixels é rejeitada, em vez de oferecer redução local; essa alternativa está pendente.
- Testar desempenho com centenas de camadas e várias borrachas. O compositor ainda recompõe a lista; falta cache de trechos estáveis. A prévia reduzida não equivale à inspeção pixel a pixel em zoom alto.
- Completar adaptação visual em janelas muito pequenas. A janela atual tem mínimo de 800 × 560 e os painéis podem ser recolhidos.
- Importador do JSON legado React, caso se deseje transferir projetos antigos. O `.maimage` atual é o formato nativo; texto usa origem no topo, não a convenção vertical do canvas React.
- Refinar a legenda para muitas tarefas, que hoje é recortada à área da imagem, e interação específica nos marcadores numerados além do destaque/tooltip dos objetos.

Não há alegação de migração integral concluída: esta é a primeira versão funcional, com núcleo e fluxos locais implementados e verificações iniciais aprovadas.

## Referências técnicas consultadas

- [WPF: criar bitmap a partir de um Visual](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/graphics-multimedia/how-to-create-a-bitmap-from-a-visual)
- [WPF: codificar Visual como imagem](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/graphics-multimedia/how-to-encode-a-visual-to-an-image-file)
- [Clipboard.GetImage](https://learn.microsoft.com/en-us/dotnet/api/system.windows.clipboard.getimage)
