# Como montar uma base de referências para o Maestro

## Começar com fichas pequenas e verificadas

Sugestão inicial: selecionar 20 músicas do seu repertório e preparar uma ficha curta de cada uma. Cada afirmação deve ter sua fonte e um estado de revisão. O objetivo inicial é fornecer contexto confiável para os quatro tópicos; a quantidade de documentos vem depois.

O [modelo JSON](modelo-referencia-maestro.json) é uma ficha para preencher com dados conhecidos e fontes. O aplicativo agora importa esse formato: use **Importar fichas JSON…** na biblioteca do karaokê para vários arquivos ou **Importar ficha desta música (JSON)…** no Maestro para vincular uma ficha explicitamente. O [exemplo fornecido de Fuel](exemplos/fuel.referencia.json) está pronto para importar, mantendo todos os fatos pendentes de revisão.

Na geração, o Maestro consulta automaticamente as fichas correspondentes e recebe a letra, harmonia e metadados já disponíveis. O .panda preserva as fichas e fontes selecionadas junto do contexto, além do resumo. Não é necessário copiar a ficha para o campo de contexto manual.

## Identificar exatamente o que está sendo descrito

Separar a obra da gravação escolhida: composição, autores e história da obra em um grupo; intérprete, álbum, edição, duração, execução ao vivo ou em estúdio em outro. O MusicBrainz distingue [obra](https://musicbrainz.org/doc/Work) e [gravação](https://musicbrainz.org/doc/Recording); seus identificadores podem ajudar a evitar misturar uma composição com um cover, remix ou interpretação ao vivo.

Usar título e artista conferidos, nomes alternativos e, quando conhecidos, identificadores de obra, gravação e edição. Campos desconhecidos ficam vazios. A identidade do arquivo de áudio local é útil para ligar a análise à gravação, mas não prova autoria.

## O que guardar por música

| Conteúdo | Dados sugeridos | Uso no Maestro |
| --- | --- | --- |
| Identidade | Título, compositores, intérpretes, álbum, versão, identificadores | Distinguir a música e sua gravação |
| Estilo e arranjo | Descrição curta da instrumentação e do arranjo, com fonte ou autoria da observação | Tipo e análise estética |
| História | Fatos breves com datas precisas e fontes específicas | Contexto histórico |
| Curiosidades | Até três fatos relevantes e verificáveis | Curiosidades |
| Análise técnica | Medidas e resultados dos detectores, versão e confiança | Avaliação musical |
| Comentários humanos | Observação, autor e data; opinião identificada como opinião | Complementar a avaliação |

Para cada fato, registrar: texto em palavras próprias, tema, fonte, URL ou referência bibliográfica, página ou instante da entrevista, responsável pela revisão, data da consulta e estado `pendente`, `confirmado`, `divergente` ou `descartado`. “Confirmado” deve representar uma revisão feita por alguém, não apenas a resposta de um modelo.

## Fontes e revisão

Priorizar créditos do lançamento, encartes, documentação oficial de artista/gravadora e entrevistas identificadas para autoria e informações da gravação. Para contexto histórico e estética, combinar bibliografia musical, trabalhos acadêmicos e publicações editoriais identificadas. Usar uma segunda fonte para informações controversas ou frequentemente repetidas sem evidência.

Quando duas fontes discordarem, preservar as duas afirmações, explicar a divergência e não transformar uma escolha automática do modelo em fato. Diferenciar ano da composição, lançamento original e lançamento da gravação selecionada.

O MusicBrainz pode ajudar na identificação. Seus dados centrais usam CC0, enquanto dados suplementares têm outra licença; registre a procedência e confira a categoria dos dados utilizados na [política de licenças](https://musicbrainz.org/doc/About/Data_License).

Guardar metadados, referências e resumos próprios. Os áudios, letras e partituras usados pelo Panda devem vir dos materiais fornecidos pelo usuário ou de uma biblioteca autorizada; a base de referência histórica não exige copiar esses conteúdos.

## Como complementar o contexto manual

Usar até 3000 caracteres, com uma estrutura simples:

- Identificação da obra e da gravação selecionada.
- Estilo e instrumentos conhecidos; indicar se a informação é fonte documental ou observação própria.
- Dois ou três fatos históricos, com a fonte de cada um.
- Uma ou duas curiosidades, com fonte.
- Limites, dúvidas ou divergências que o Maestro deve preservar.

Um link sozinho não entrega seu conteúdo ao modelo nesta versão. Incluir também o fato ou resumo relevante em palavras próprias. O aplicativo atribui o contexto ao usuário, sem verificar automaticamente os links.

## Evolução recomendada da busca

O projeto já possui `MusicKnowledgeStore`, com identidade do áudio, anotações, trechos e armazenamento opcional de vetores. A base documental do Maestro guarda fichas validadas em `%LOCALAPPDATA%\Panda\Maestro\Referencias`; os relatórios existentes do tutor são transferidos para o contexto da mesa quando ela é aberta. Uma evolução futura pode integrar a recuperação desses trechos sem perder as fontes das fichas.

A busca implementada usa songId ou título/artista normalizados, reconhecendo também nomes no formato artista - título. Gravações ambíguas exigem vinculação explícita. Depois, se o volume justificar, pode ser acrescentada busca semântica com embeddings. O Ollama documenta [embeddings para busca e recuperação de contexto](https://docs.ollama.com/capabilities/embeddings); indexação e consulta devem usar o mesmo modelo de embeddings. Não presumir que os modelos Qwen de conversa instalados já oferecem essa capacidade.

Na geração futura, selecionar apenas trechos relevantes à música identificada e aos quatro tópicos, enviar suas referências junto e exigir vínculo entre afirmações e fontes. Não usar um resumo gerado pelo Maestro como fonte independente para validar outro resumo.

Critérios para avaliar a base: identidade correta da gravação, fatos ligados a fontes, divergências preservadas, ausência de informação tratada explicitamente e capacidade de atualizar uma fonte sem perder a revisão anterior.
