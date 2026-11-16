# Editor de Imagem — WPF componentizado

Arquivos para sobrepor no projeto MaestriniDev existente. Mantém Page1Window e reaproveita a lógica do code-behind original fornecido.

## Organização

- Windows/Page1Window.xaml + .xaml.cs: orquestração da janela e lógica já existente.
- Windows/Editor/Components/EditorControl.cs: encaminhamento de eventos dos UserControls para Page1Window.
- EditorToolbar, EditorSteps, EditorTools, EditorCanvas, EditorSidebar e EditorFooter: grandes áreas da janela.
- EditorArea, EditorLayers, EditorTracking: painéis independentes.
- EditorAppearance, EditorBorderProperties, EditorFillProperties, EditorTextProperties e EditorTransform: cartões de propriedades.
- Resources/ImageEditorTheme.xaml: estilos e tokens visuais.

## Integração

1. Faça backup de Windows/Page1Window.xaml e Windows/Page1Window.xaml.cs.
2. Copie a pasta Windows/Editor/Components para o projeto e substitua os dois arquivos de Windows.
3. Copie Resources/ImageEditorTheme.xaml; mantenha o Resources/NativeTheme.xaml existente.
4. Verifique se o projeto WPF utiliza os SDK defaults de compilação de Page e Compile.
5. Faça build em Windows com o .NET SDK apropriado.

## Compatibilidade e limites

A imagem de referência é conceitual; controles WPF nativos podem diferir de detalhes visuais. Foram mantidos os comandos existentes: criação, importação, colagem, captura, salvamento, exportação, edição por camada, desfazer/refazer, zoom, recorte e rastreamento.

Foram acrescentados ao modelo serializado ImageItem os campos ObjectOpacity (1 por padrão), BorderOpacity (1) e TextColor (nullable, com fallback para Color), mantendo a leitura de projetos anteriores. O preenchimento continua em Opacity e sua faixa 0..1. TextColor é usado para renderizar texto.

Não foi possível compilar ou executar a solução neste ambiente sem SDK .NET/WPF para Windows; valide o build no seu projeto original.
