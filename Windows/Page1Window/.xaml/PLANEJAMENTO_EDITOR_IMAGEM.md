# Planejamento — editor de imagem local em WPF

Data: 15/11/2026. Status: estudo e planejamento; implementação não iniciada.

## Objetivo e localização

Transformar o editor React de `D:\Web\x\src\components\ImageEditorModal` em uma janela nativa, com toda a edição executada localmente, usando XAML e C#. As extensões corretas são `.xaml` e `.xaml.cs`.

Este planejamento fica no diretório solicitado: `D:\Software\dev\Maestrini Dev\Windows\Page1Window\.xaml`.

Já existem os arquivos `D:\Software\dev\Maestrini Dev\Windows\Page1Window.xaml` e `Page1Window.xaml.cs`. Eles serão o ponto de entrada da implementação futura. Não criar outra classe XAML com o mesmo nome dentro desta pasta de planejamento. O projeto é WPF (`UseWPF=true`), destinado a `net10.0-windows`; a janela usa o namespace `MaestriniDev.Windows`, embora o RootNamespace do projeto seja diferente. Preservar a correspondência entre `x:Class` e a classe parcial.

“Pacote” é interpretado aqui como o conjunto de fontes XAML/C# integrado ao aplicativo, não como publicação NuGet. A primeira entrega deverá manter a interface no XAML e o comportamento no code-behind, com classes auxiliares internas organizadas por responsabilidade no mesmo `.xaml.cs`. Uma extração posterior para biblioteca poderá separar essas classes sem alterar o modelo de documento.

## Inventário do componente estudado

| Origem React                                             | Responsabilidade                                                      | Equivalente planejado                               |
| -------------------------------------------------------- | --------------------------------------------------------------------- | --------------------------------------------------- |
| `ImageEditorModal.tsx`                                   | Composição, estados vazio/carregando/erro, área de desenho e recorte  | Grid principal e estados visuais da janela          |
| `components/EditorHeader.tsx`                            | Captura, colagem, importação, exportação, confirmação e envio         | Barra de ações locais                               |
| `components/EditorToolbar.tsx`                           | Seis ferramentas, limpar, histórico e zoom                            | Barra lateral com comandos                          |
| `components/EditorProperties.tsx`                        | Dimensões, camadas, cores, vínculo, espessura, texto, rotação e zoom  | Painéis de propriedades e lista de objetos          |
| `components/ConfigPanel.tsx`                             | Painéis recolhíveis e reordenáveis                                    | Expander com arraste e alças de tamanho             |
| `components/TrackingWorkspace.tsx`                       | Criar, ativar e editar passos por cor                                 | Formulário e cartões de rastreamento                |
| `components/EditorFooter.tsx`                            | Estado do documento, passo ativo, atalhos, histórico e zoom           | Barra inferior                                      |
| `useImageEditor.ts`                                      | Estado, importação em fila, entrada, seleção, transformações, recorte | Controlador local e máquina de estados de interação |
| `useEditorHistory.ts`                                    | Até 50 snapshots de objetos, base e dimensões                         | Histórico de documentos imutáveis                   |
| `useImageExport.ts`                                      | Renderização final e documento editável separados                     | Exportação PNG e persistência local                 |
| `useScreenCapture.ts`                                    | Captura de tela/janela com cancelamento                               | Captura nativa do Windows                           |
| `geometry.ts`                                            | Hit testing, resize, rotação, medidas de texto, âncoras e cores       | Geometria em coordenadas do documento               |
| `canvasRendering.ts`                                     | Traços, borracha, retângulos, imagens e texto                         | Compositor local compartilhado                      |
| `trackingExport.ts`                                      | Marcadores numerados e legenda da exportação                          | Renderização opcional de rastreamento               |
| `types.ts`, `constants.ts`                               | Contratos, ferramentas, parâmetros e limites                          | Modelos tipados e constantes                        |
| `styles.ts`, `ui/Button.tsx`, `dialog.tsx`               | Layout, tema, botões, foco, diálogo e transições                      | Recursos XAML, templates e janela nativa            |
| `FloatingImageEditor.tsx`, `PictureInPictureOptions.tsx` | Janela destacada, PiP, ciclo de vida e tema                           | Janela WPF e serviço WindowPip existente            |
| `TicketImageMarkerPreview.tsx`                           | Prévia vetorial, marcadores e destaque interativo de passos           | Prévia local com tooltip e seleção de passo         |
| `ticketImageEvidence.ts`                                 | Documento, marcadores, store e eventos                                | Documento local e resultado em memória              |
| `ticketImageDrafts.ts`                                   | Rascunhos por operador/chamado                                        | Rascunhos locais por documento                      |
| `index.ts`                                               | Exportações públicas                                                  | Construtor e contrato de resultado da janela        |

A integração em `src/components/TicketImages.tsx` foi examinada para identificar a fronteira com a rede: consulta de chamados, carregamento, salvamento e exclusão remotos estão fora do núcleo de desenho. A prévia também depende de contexto de comentários e diretório de usuários; essas dependências não devem entrar no editor local.

## Escopo funcional a preservar

1. Importar imagem de arquivo, arrastar do Explorer e colar imagem da área de transferência. Processar importações em sequência para não perder camadas em operações rápidas.
2. Inserir imagens como objetos móveis, redimensionáveis e rotacionáveis. Na primeira importação, criar uma base transparente do tamanho da imagem; nas seguintes, centralizar a camada e reduzir apenas quando necessário para caber.
3. Abrir documento existente com imagem base, objetos e passos já restaurados.
4. Capturar tela ou janela localmente. Na origem, essa ação substitui a base e reinicia objetos/passos; preservar essa distinção em relação a importar uma camada, com tratamento de edição não salva.
5. Ferramentas: selecionar, lápis, borracha, retângulo, texto e recorte.
6. Selecionar do topo para o fundo; mover traços e objetos; oito alças de tamanho e alça de rotação para retângulos, imagens e textos.
7. Rotação livre; Shift ajusta em incrementos de 5 graus; R gira 15 graus; presets 0, 45, 90, 180, 270 e 315 graus; botão para zerar.
8. Retângulos com cor/espessura de borda, preenchimento transparente ou colorido e opacidade independente da borda.
9. Texto com conteúdo, cor, tamanho e peso normal/negrito. A origem oferece textarea, mas desenha com uma chamada única de fillText; suporte real a várias linhas será melhoria explícita, com medição e renderização consistentes.
10. Lista de elementos, seleção pelo painel, trazer para frente, enviar para trás, excluir selecionado e limpar todos os objetos sem remover a base.
11. Recortar a base e transladar os objetos para a nova origem, conservando a editabilidade e os vínculos. Objetos fora da área permanecem no documento, mas ficam visualmente recortados.
12. Alterar a área editável sem escalar os objetos nem rasterizar suas camadas. Também permitir criar uma área vazia.
13. Zoom de 10% a 300%, incrementos de 10 pontos percentuais, rolagem e ajuste à área visível sem ampliar automaticamente além de 100%.
14. Histórico, propriedades recolhíveis/reordenáveis/redimensionáveis, área de desenho ajustável e regiões de rastreamento ajustáveis.
15. Passos com ID, nome, descrição e cor; ativar/desativar; editar nome/descrição/cor; vincular/desvincular objetos; mostrar contagem de objetos sem contar borracha.
16. Recolorir os objetos vinculados quando a cor do passo mudar, preservando preenchimentos transparentes e sem recolorir a borracha.
17. Exportar PNG com ou sem marcadores e legenda, salvar documento editável, restaurar rascunho e confirmar resultado local.
18. Prévia local dos passos: marcador, descrição, destaque e limpeza do destaque. Comentários de chamados, menções e identificação de usuários ficam fora do pacote por dependerem do sistema externo.

## Limites observados e regras propostas

| Parâmetro         | Origem                                                | Plano                                                                                   |
| ----------------- | ----------------------------------------------------- | --------------------------------------------------------------------------------------- |
| Arquivo importado | Até 20 MiB                                            | Manter; validar também dimensões decodificadas                                          |
| Área editável     | Eixos de 1 a 8192; até 16.777.216 pixels              | Manter para criação/resize; aplicar orçamento de memória à importação e captura         |
| Recorte           | Mínimo de 50 px por eixo                              | Aceitar inclusive exatamente 50, eliminando diferença entre botão e validação da origem |
| Espessura         | 1–20 px; padrão 3                                     | Manter                                                                                  |
| Texto             | Painel 10–72 px; padrão 36 em negrito; resize até 200 | Manter e tornar o painel capaz de representar tamanhos obtidos pelo resize              |
| Histórico         | 50 snapshots                                          | Manter limite de quantidade e acrescentar orçamento de memória                          |
| Passo novo        | Código 32, nome 80, descrição 240 caracteres          | Validar também na edição e reabertura                                                   |
| Código de passo   | Obrigatório, único ignorando maiúsculas em pt-BR      | Manter juntamente com nome obrigatório                                                  |
| Cores             | Nove cores e escolha personalizada                    | Preservar a paleta do arquivo constants.ts                                              |

Os limites de pixels da origem se aplicam ao resize, não a todas as entradas. Aplicá-los cegamente à captura pode rejeitar monitores de alta resolução; oferecer redução local explícita quando a entrada ultrapassar o orçamento, sem reduzir silenciosamente.

## Organização do XAML

O layout terá cabeçalho de ações, região de rastreamento, corpo central e rodapé. O corpo conterá ferramentas à esquerda, superfície de imagem com ScrollViewer no centro e propriedades à direita. GridSplitter e alças substituirão o resize CSS; Expander substituirá details/summary.

Definir recursos de cores, tipografia, ícones vetoriais, botões, estados ativos/desabilitados, foco e mensagens. Reutilizar o tema nativo existente quando compatível, sem modificar recursos globais para resolver apenas este editor. Para futura distribuição isolada, listar as dependências de NativeTheme e WindowPip ou incorporar os recursos mínimos no par de arquivos.

Planejar tamanho inicial próximo de 1400 × 900, limitado à área útil do monitor. Em janelas menores, recolher propriedades e permitir rolagem das ações; a área de desenho deve continuar utilizável. Não usar um Viewbox para substituir toda a responsividade normal. O WindowPip existente já utiliza Viewbox no modo compacto: considerar essa transformação na conversão de entrada e testar entrada/saída de PiP sem recriar o documento.

## Organização do C#

Manter no code-behind a janela e os eventos de UI, com classes auxiliares internas, inicialmente no mesmo arquivo:

- `EditorDocument`: versão de formato, ID, dimensões, referência da base, objetos ordenados, passos, preferência de overlay e datas.
- `CanvasItem`: identidade e vínculo opcional; variantes `StrokeItem`, `RectangleItem`, `TextItem` e `ImageItem`. Imagem ganha tipo próprio em C#, com conversão do rectangle/imageDataUrl original se houver importação de JSON legado.
- `TrackingStep`: ID interno estável, código legível, nome, descrição e cor.
- `EditorSession`: ferramenta, seleção, zoom, estado de carregamento, erro, propriedades padrão e gesto em andamento.
- `InteractionState`: Idle, DrawingStroke, CreatingRectangle, Moving, Resizing, Rotating e Cropping. Um gesto ativo por vez; capturar e liberar o ponteiro; tratar perda de captura e cancelamento.
- `EditorGeometry`: transformações, limites, medidas de texto, hit testing e âncoras.
- `EditorRenderer`: única interpretação de ordem, alfa, texto e transformações para tela, prévia e exportação.
- `EditorHistory`: snapshots imutáveis com compartilhamento de imagens, undo/redo e descarte de redo após nova edição.
- `LocalDocumentStore`, `LocalImageIO`, `ScreenCapture`: persistência, arquivos/clipboard e captura, sem clientes HTTP.

Usar notificações de propriedade e coleções observáveis onde houver binding. Separar o documento persistido do estado transitório da janela. Não salvar objetos WPF, delegates, handles nativos ou caminhos temporários como conteúdo do documento.

## Renderização e geometria: primeira prova técnica

Usar pixels da imagem como unidade do documento. Zoom, DPI e escala do PiP são transformações de apresentação. Converter eventos pela transformação inversa completa da superfície, evitando aplicar o zoom duas vezes. A exportação deve usar exatamente Width × Height pixels, independentemente de monitor e tamanho da janela.

Desenhar base e objetos em ordem; manter seleção, alças e prévia de recorte em camada visual separada que nunca entra no PNG. Para geometria e texto, usar primitivas WPF e medição compatível com a renderização; validar diferenças de fonte em relação ao sans-serif do navegador.

A borracha é o maior risco técnico: `destination-out` remove alfa de tudo que já foi desenhado, inclusive a base. Objetos desenhados depois da borracha permanecem visíveis. Pintar de branco, usar apenas InkCanvas ou aplicar uma máscara global a todos os objetos não preserva essa regra.

Proposta inicial sem biblioteca adicional: renderizar os trechos da lista entre borrachas com DrawingVisual/RenderTargetBitmap, aplicar cada máscara de borracha a um buffer Pbgra32 com WriteableBitmap e continuar a composição. Multiplicar alfa e canais pré-multiplicados pela cobertura inversa da máscara. Compartilhar esse compositor entre tela e exportação e manter cache dos trechos estáveis. Validar correção e custo antes de construir todas as ferramentas. Se o protótipo não atingir fluidez, revisar o compositor e suas dependências explicitamente antes de prosseguir.

A prévia SVG atual usa uma máscara de borracha global apenas nos objetos, diferente do canvas de edição/exportação. A versão WPF deverá usar a regra sequencial do canvas em todas as saídas. Isso é uma correção deliberada de inconsistência.

Redimensionamento rotacionado deve usar o espaço local do objeto e manter a alça oposta fixa. Texto deve calcular tamanho a partir do snapshot inicial do gesto; não multiplicar repetidamente o tamanho já alterado. Tamanho visual e tolerância de clique das alças devem permanecer úteis em qualquer zoom.

## Histórico e edição de propriedades

Uma operação concluída equivale a uma entrada: traço, movimento, resize, rotação, reordenação, recorte, mudança de área, importação, exclusão ou edição de propriedade. Não adicionar uma entrada por evento de mouse. Cancelar um gesto restaura o snapshot inicial.

Na origem, passos não fazem parte dos snapshots e a recoloração altera inclusive snapshots anteriores. A proposta WPF é corrigir isso: guardar também passos e vínculos e permitir desfazer recolorações sem reescrever o passado. Agrupar digitação e sliders em transações por confirmação/perda de foco/fim do gesto.

As propriedades da ferramenta e as do objeto selecionado devem ser explicitamente separadas. Na origem, vários controles alteram apenas os padrões para a próxima criação. Na versão planejada, o painel deve identificar o alvo e permitir editar o selecionado com histórico, evitando controles que parecem editar mas não alteram o objeto.

## Operação totalmente local

Remover do novo fluxo seleção/envio para chamado, autenticação, IDs remotos, versões de servidor, comentários remotos, eventos de navegador e carregamento de URLs HTTP/HTTPS. Entrada aceita arquivo local, bytes, clipboard ou documento local. Não usar WebView, servidor localhost, ponte React, CDN ou telemetria no editor.

Trocar “Upload” por “Adicionar imagem”, “Enviar para chamado” por “Salvar projeto” e “Baixar print” por “Salvar PNG”. A origem usa a mesma composição para print e exportação; oferecer um fluxo claro de PNG sem prometer captura da interface. “Confirmar” retorna um resultado em memória ao aplicativo chamador, sem rede.

Formato proposto do projeto: arquivo ZIP com extensão própria a definir, `manifest.json`, `base.png`, imagens de camadas em `assets/` e prévia PNG opcional. Persistir objetos, ordem, coordenadas, rotações, passos e opção de overlay. Deduplicar imagens por conteúdo; evitar repetir base64 em cada snapshot. Abrir usando DTOs tipados, validar versão, dimensões, números finitos, referências e tamanho descompactado; não executar XAML vindo do arquivo.

Salvar de forma atômica com temporário e substituição após conclusão. Rascunhos em `%LocalAppData%\MaestriniDev\ImageEditor\Drafts`, identificados por documento. Indicar alterações não salvas; ao fechar ou substituir documento, oferecer salvar/descartar/cancelar. Reabrir deve manter objetos editáveis, nunca usar o PNG final como substituto silencioso do projeto.

Captura: primeira entrega deve incluir seleção local de monitor ou janela, captura de um quadro, cancelamento e descarte de recursos. Prototipar a interoperabilidade nativa compatível com o target atual antes de escolher a implementação final; evitar prometer uma API ainda não verificada. Suportar clipboard via Win+Shift+S como alternativa complementar. Ocultar/restaurar o editor quando necessário e tratar DPI, múltiplos monitores e conteúdo não capturável.

## Etapas de construção e critérios de saída

| Etapa                         | Entrega                                                                      | Critério para avançar                                                                    |
| ----------------------------- | ---------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------- |
| 1. Fundação e prova gráfica   | Modelos, superfície, compositor, geometria e caso com borracha entre camadas | PNG e prévia respeitam ordem, alfa e dimensões; interação correta em DPI/zoom diferentes |
| 2. Janela e entradas          | XAML completo, estados, arquivo, drop, clipboard, canvas vazio e fila        | Primeira imagem e imagens adicionais viram camadas sem perda de estado                   |
| 3. Ferramentas básicas        | Lápis, borracha, retângulo, texto, seleção e exclusão                        | Cada criação e exclusão desfaz/refaz corretamente                                        |
| 4. Transformações             | Movimento, oito alças, rotação, presets, lista e ordem de camadas            | Objetos rotacionados não saltam; um gesto gera uma entrada                               |
| 5. Recorte e área             | Recorte editável, resize da área, zoom e ajuste                              | Camadas e vínculos sobrevivem; undo restaura base e dimensões                            |
| 6. Rastreamento               | Criação/edição de passos, vínculos, recoloração e prévia                     | Contagens, cores, marcadores e IDs permanecem coerentes após undo/redo                   |
| 7. Arquivos locais            | PNG, projeto editável, reabertura, rascunhos e resultado local               | Salvar/reabrir preserva dados e aparência sem acesso à rede                              |
| 8. Captura e janela flutuante | Captura nativa, cancelamento, PiP e restauração                              | Capturar e alternar PiP não corrompem sessão nem deixam recursos ativos                  |
| 9. Acabamento e validação     | Painéis ajustáveis, teclado, foco, erros, desempenho e comparação visual     | Matriz de aceite completa; build e verificação offline concluídos                        |

Todas as etapas fazem parte da entrega completa; não encerrar a migração após apenas reproduzir o layout.

## Matriz de aceite

- Importar PNG transparente, JPEG, imagem inválida, arquivo acima do limite e várias imagens em sequência; documentar os formatos efetivamente suportados pelo decoder local.
- Colar com e sem imagem disponível; não interceptar colagem de texto em campos de edição.
- Desenhar, mover e transformar a 10%, 100% e 300%; repetir em DPI de 100%, 150% e 200%, inclusive PiP.
- Borracha sobre base e objetos anteriores; objeto posterior à borracha; ordem invertida; exportação com alfa idêntico ao esperado.
- Rotacionar e redimensionar texto/imagem/retângulo; testar alças nos quatro quadrantes e Shift.
- Recortar exatamente 50 × 50 e rejeitar menor; testar objetos parcialmente externos e restauração por undo.
- Ampliar/reduzir canvas sem escalar camadas; validar limites, campo vazio, decimais e valores negativos.
- Desfazer/refazer mais de 50 operações, editar após undo, recolorir passos e desfazer sem perder metadados.
- Criar códigos duplicados com caixa diferente; editar descrição, desvincular elemento e conferir contagem sem borracha.
- Exportar com/sem overlay, sem alças/seleção; testar imagens pequenas, muitos passos e descrições longas sem dimensões negativas ou desenho fora da área.
- Salvar, fechar e reabrir projeto; confirmar editabilidade, camadas de imagem, IDs, rotação, ordem e transparência. Tratar arquivo corrompido sem substituir a sessão válida.
- Atalhos Ctrl+Z, Ctrl+Shift+Z, Ctrl+V, Delete, R e Escape; não disparar exclusão/rotação enquanto digita. Escape cancela a interação antes de fechar a janela.
- Capturar/cancelar, fechar durante importação, falha de gravação, perda de captura do mouse e alternância de PiP.
- Executar o editor com rede indisponível e verificar ausência de chamadas originadas por ele. A aplicação hospedeira possui outras funções de rede: a exigência local se refere ao editor.

Testes automatizados prioritários: geometria rotacionada, histórico/transações, serialização de ida e volta e composição alfa/ordem. Verificação visual/manual: layouts, captura, clipboard e PiP. Medir tempo de interação e memória com imagem grande e centenas de objetos antes de definir metas finais de desempenho.

## Situação desta entrega

Foi realizada análise estática dos 25 arquivos do diretório do editor, da integração de chamados relevante e da janela WPF existente. Não foi executado o editor React nem uma comparação visual em funcionamento. O plano distingue comportamentos observados de melhorias propostas; APIs de captura e desempenho do compositor precisam de prova na implementação.

Somente este documento foi adicionado. O React, os arquivos XAML/C# existentes e as alterações já presentes no repositório foram preservados. Nenhum build foi necessário nesta etapa documental.
