# Janelas em PiP

## Estado revisado

O aplicativo usa janelas WPF nativas. O cubo abre HTTP, Flow/Network, notas e duas páginas vazias. As faces COL e LOG atualmente abrem instâncias independentes do editor de notas. O componente CollectionsWindow também existe, embora não seja o destino atual de COL. O protótipo MainWindow.Cubo3D e a integração React continuam excluídos da compilação.

Antes desta alteração, somente o cubo oferecia o controle de Topmost. O PiP agora é compartilhado por todas as sete classes de janela ativas, sem alterar seus editores, histórico, solicitações ou armazenamento.

## Uso

- **PiP**, na barra superior, compacta a janela e a mantém sobre outros aplicativos. O conteúdo continua interativo, reduzido proporcionalmente. A janela pode ser movida pela barra e redimensionada pelas bordas.
- **Restaurar** recupera o tamanho, a posição, o estado e a opção de permanecer à frente que existiam antes do PiP.
- **Ctrl+Alt+P** alterna o modo da janela atual.
- **⋯ → Todas em PiP** aplica o modo às janelas abertas e às novas janelas desta sessão.
- **⋯ → Restaurar todas as janelas** restaura as abertas e desativa a entrada automática de novas janelas em PiP.
- A escolha individual pode ser alterada mesmo com o modo global ativo. As preferências não são persistidas entre sessões.

O modo usa a própria janela, sem copiar o documento nem criar uma segunda sessão. O conteúdo complexo, como a grade de rede, fica menor; restaure a janela para leitura em tamanho normal. O título nativo e os controles de fechamento continuam disponíveis.

## Validação

Compilação sem erros ou avisos. Verificação funcional WPF de ativação individual/global, limite de tamanho, Topmost, preservação do mesmo editor e das alterações, restauração de limites/posição/tamanho, manutenção da fixação original, novas janelas herdando o modo global e remoção das referências ao fechar.
