# Planejamento: pergunteAoMaestroIa e união de letra com harmonia

Este documento é somente planejamento. Não implementa nem executa novos modelos, reconhecimento de acordes ou alterações no contrato do karaokê.

Atualização: a primeira versão do resumo local foi implementada posteriormente e está documentada em [MAESTRO-IA.md](MAESTRO-IA.md). A união com SongChart e acordes permanece como planejamento.

## Experiência pretendida

Ao selecionar uma música na futura biblioteca, mostrar um resumo salvo, sem consultar a IA novamente a cada seleção. Exibir quatro tópicos curtos, com cerca de 40 a 60 palavras cada:

1. Tipo de música e análise estética: estilo provável, instrumentação, textura e caráter da interpretação.
2. Contexto histórico: autoria, lançamento e contexto da obra, quando houver identificação confirmada e fontes.
3. Curiosidades: até duas informações verificadas sobre a música ou seus autores.
4. Avaliação musical: comentários sobre a interpretação, arranjo, dinâmica e aspectos para estudo, distinguindo observação e opinião.

Prever estados “Ainda não analisada”, “Analisando”, “Resumo disponível” e “Análise indisponível”, além de atualizar a análise explicitamente. Informações históricas desconhecidas devem permanecer desconhecidas, sem preenchimento inventado.

## Entrada da música e papel do Ollama

O nome da funcionalidade será `pergunteAoMaestroIa`. Ela será separada da conversa atual do tutor e terá configuração e cache próprios.

Analisar a música completa no fluxo de áudio; o envio de um WAV ao Ollama depende de suporte real de áudio pelo modelo e pelo runtime escolhidos. Um modelo somente de texto deve receber um relatório estruturado de toda a música produzido pelos analisadores de áudio, acompanhado de metadados e, quando disponível, letra fornecida pelo usuário. Não presumir que anexar um caminho de arquivo permite ao modelo ouvir a música.

O código atual tem `qwen3:4b` como padrão em PetChatConfiguration; isso não confirma o melhor modelo instalado no computador. Antes da implementação, inventariar os modelos locais, RAM, GPU e VRAM. Escolher a configuração pela qualidade em um conjunto pequeno de músicas e pelo consumo de memória, sem baixar modelos ou iniciar uma análise nesta etapa de planejamento.

Prever saída estruturada com os quatro tópicos, observações de incerteza, versão do modelo, data da análise, versão do contrato e referências consultadas. Usar resposta curta e configuração que favoreça consistência. Definir limites de contexto e tempo após medir a máquina, sem fixar valores de GPU ou tamanho de modelo sem evidência.

Separar observações do áudio de fatos sobre a obra. Título e artista precisam de confirmação; reconhecimento de estilo ou acordes não prova identidade. Para histórico e curiosidades, consultar fontes na futura etapa de pesquisa e guardar os links junto das afirmações. O Ollama local, sozinho, não confirma fatos atuais nem fornece pesquisa na internet automaticamente.

## Detecção de acordes independente

Manter o detector de acordes como uma etapa própria, usando o analisador já existente. O detector fornece eventos com início, fim, símbolo e confiança; o Maestro recebe esse resultado como contexto e produz o texto explicativo. A resposta textual não deve alterar automaticamente a harmonia detectada.

Guardar a saída original do detector, sua versão, configurações e a edição revisada pelo usuário. Representar trechos sem acorde e baixa confiança explicitamente. Permitir editar um acorde sem refazer a letra ou todo o resumo.

## Contrato SongChart fornecido

O anexo com Zod é uma boa base conceitual: metadados, seções, catálogo de acordes, eventos de harmonia e letra permanecem separados, unidos por tempo e identificadores estáveis. Como o aplicativo é WPF/C#, a implementação futura deve definir DTOs e validações equivalentes; não adicionar dependência de TypeScript ou Zod ao runtime apenas para ler JSON.

Adotar milissegundos inteiros e uma referência temporal explícita para o áudio original completo. Os documentos atuais do karaokê usam segundos relativos à voz: será necessário converter unidades e mapear os tempos da faixa de voz para a referência original. Cortes, fades e deslocamentos da mesa permanecem como ajustes de reprodução; qualquer exportação renderizada deve registrar seu próprio mapeamento temporal. Não somar duas vezes o offset do LRC e o ajuste manual do Panda, nem gravar a latência do dispositivo como se fosse um ajuste da música.

Preservar os tempos por palavra existentes ao criar os segmentos. Cada segmento deve ter início e fim quando conhecidos; importar LRC simples fornece apenas o início da linha e não cria sincronização verdadeira por palavra ou sílaba. Acordes instrumentais devem funcionar sem âncora de letra.

Revisões previstas para o contrato:

- IDs únicos para linhas, segmentos, seções, eventos e posições de acordes.
- Conferência de referências de seção, acorde, voicing, segmento e evento de repetição, além da validação atual de chordId e lineId.
- Catálogo e IDs internos consistentes, posição de caractere dentro dos limites da linha e voicing pertencente ao acorde correto.
- Tempos ordenados, finitos e dentro da duração, segmentos dentro de suas linhas, duração positiva para eventos que exigem duração e tratamento explícito para sobreposições legítimas.
- Repetições sem ciclos e com referências válidas; informação de compasso e batida como enriquecimento, sem inventá-la quando não foi detectada.
- Tom, afinação, capotraste e BPM desconhecidos podem ficar ausentes. Não preencher C maior como se tivesse sido detectado.
- Confiança, origem automática ou manual e versões dos analisadores para os resultados musicais.
- Versões distintas para o pacote .panda e para o SongChart, com migração e preservação dos pacotes antigos.

## Compatibilidade com LRC e .panda

Manter LRC como exportação de letra sincronizada para outros programas. O arquivo LRC não precisa carregar todo o catálogo de acordes, posições de violão e resumo histórico.

O futuro pacote .panda poderá incluir, além dos arquivos atuais, um SongChart consolidado, o resultado bruto do detector de acordes e o resumo do Maestro com suas fontes. O manifesto indicará caminhos e versões. Pacotes antigos continuarão abrindo mesmo sem esses documentos opcionais.

Na importação de LRC, ler todos os metadados antes de aplicar o offset global, aceitar múltiplos timestamps por linha, diferenciar LRC simples de Enhanced LRC e preservar marcadores vazios de fim de verso. A duração declarada deve ajudar a fechar a última linha; a duração padrão é apenas uma estimativa quando faltam dados. Evitar tratar timestamps simultâneos como linhas de duração zero sem uma regra definida.

## Ordem de implementação futura

1. Fechar a referência temporal, a identidade da música, o contrato C# e as regras de validação, usando exemplos e arquivos do usuário.
2. Importar a letra atual para o SongChart e exportar novamente sem perder os tempos por palavra.
3. Adaptar a detecção de acordes independente e oferecer revisão manual.
4. Exibir acordes e letra pela mesma referência temporal e salvar os documentos opcionais no .panda.
5. Inventariar os modelos e a máquina, medir a configuração do Maestro e implementar o resumo curto com cache e fontes.
6. Integrar o resumo à futura seleção de músicas, incluindo invalidação do cache quando áudio, metadados ou análise mudarem.

Critérios de aceitação: letra permanece sincronizada após salvar e importar; acordes instrumentais aparecem sem letra; edição de acordes não altera a letra; histórico sem fonte é indicado como indisponível; pacotes antigos abrem; selecionar uma música com resumo em cache não dispara uma nova análise.
