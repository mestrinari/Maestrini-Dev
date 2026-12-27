# MusicBrainz no Maestro

Na janela **Pergunte ao Maestro IA…**, use **Buscar no MusicBrainz…**. O título, artista e álbum conhecidos já vêm preenchidos pelo contexto da música e pelas fichas.

## Seleção da gravação

1. Ajuste os filtros opcionais: usar o álbum conhecido e incluir/excluir versões cujo comentário contém “live”. Excluir esse comentário não comprova que uma gravação seja de estúdio.
2. Escolha a gravação na lista de resultados. A lista mostra crédito de artista, duração quando disponível, comentário de desambiguação, edições e score de busca. O primeiro resultado e o maior score não são selecionados automaticamente.
3. Escolha a edição correspondente ou mantenha sem edição. A lista de edições retornada pelo MusicBrainz pode ser parcial; a data da edição escolhida não é tratada como a data de composição ou de lançamento original.
4. Se houver várias obras executadas na gravação, escolha a obra da ficha ou mantenha sem vínculo.

Depois da consulta, a ficha é salva na base local e vinculada à música. Clique em **Gerar resumo** para o Ollama usar os novos dados e fontes. Exportar o .panda inclui o contexto, as fontes e o resumo, quando gerado. A importação posterior funciona sem nova consulta ao MusicBrainz ou ao Ollama.

## Dados e procedência

A integração consulta metadados: gravação, créditos de artista, obras executadas, relações de autoria, edições, datas parciais, MBIDs, ISRC e ISWC quando disponíveis. Não baixa áudio, letras, partituras ou páginas de letras. A busca envia apenas título, artista e filtros selecionados ao MusicBrainz.

Os IDs e fatos são extraídos diretamente do JSON da API em C#, sem pedir que o modelo recrie identificadores. Compositor, letrista e autor genérico (“writer”) são mantidos em papéis distintos; o campo de compositores recebe apenas relações de composição. O campo álbum só é preenchido automaticamente para edições cujo grupo esteja identificado como Album.

Cada conjunto de dados tem uma referência consultável da gravação, obra ou edição. Fichas e fatos coletados permanecem com revisão **pendente**. Uma fonte do catálogo não é apresentada como uma revisão humana nem como prova definitiva de dados controversos.

Quando a referência atual tem a mesma identidade textual e nenhum MBID incompatível, a integração preserva seus fatos manuais e adiciona as novas fontes e fatos. Um MBID conhecido de outra gravação impede essa fusão. O resumo anterior é invalidado ao vincular os novos dados, para que ele não apareça como se já tivesse usado as fontes novas.

## Rede e cache

- API pública de leitura: `https://musicbrainz.org/ws/2/`.
- User-Agent identificado: `PandaMaestro/1.0 (+https://github.com/mestrinari/Maestrini-Dev)`.
- Fila compartilhada pelo aplicativo e intervalo mínimo de 1,1 segundo entre inícios de requisições.
- Respostas 429/503 recebem até duas novas tentativas, com espera e respeito ao Retry-After dentro dos limites da operação.
- Prazo de até 25 segundos por tentativa e cancelamento disponível na janela.
- JSON limitado a 2 MiB por resposta, gravação de cache por arquivo temporário e validade de 7 dias.
- Cache: `%LOCALAPPDATA%\Panda\Maestro\MusicBrainz`.

Falha de rede ou seleção cancelada preserva as fichas anteriores. O aplicativo não faz consultas periódicas em segundo plano. A leitura de um pacote não dispara esta busca.

A coleta genérica de artigos web e o processo de extrator/juiz do exemplo Python não fazem parte desta integração de metadados. O Ollama continua gerando os quatro tópicos a partir do contexto local e das referências registradas.

## Referências técnicas

- [API MusicBrainz: entidades, inclusões e relações](https://musicbrainz.org/doc/MusicBrainz_API).
- [Campos de busca de gravações](https://musicbrainz.org/doc/MusicBrainz_API/Search#Recording).
- [User-Agent, limites de frequência e recomendações de uso](https://musicbrainz.org/doc/MusicBrainz_API/Rate_Limiting).

Os testes locais usam respostas simuladas para distinguir papéis de autoria, preservar IDs, datas parciais e fatos manuais, recusar IDs inválidos e exercitar cache e recuperação de indisponibilidade temporária. O teste de rede real é separado porque a API pode retornar 503 durante períodos de carga.
