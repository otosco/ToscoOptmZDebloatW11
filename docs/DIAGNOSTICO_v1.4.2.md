# Diagnóstico v1.4.2

Revisão estática do código (sem executar o aplicativo, que exige administrador) e aplicação das correções de baixo risco. Os 15 testes novos e os 282 anteriores passam.

## Achados e ações

| Sev. | Achado | Ação na v1.4.2 |
|---|---|---|
| Média | `ProcessCommandRunner` lia a saída padrão de forma síncrona antes de `WaitForExit`: um processo travado com o pipe aberto nunca atingia o timeout de 30 s e congelava a operação. | Corrigido: leitura assíncrona dos dois fluxos e timeout efetivo (teste novo). |
| Média | Comandos (`bcdedit`, `powercfg`, `schtasks`, `powershell`) eram chamados pelo nome; o app roda como administrador e o Windows procura primeiro na pasta do executável. Um `.exe` homônimo ao lado dele seria executado elevado. | Corrigido: resolução fixa em `%WINDIR%\System32` (`ResolverExecutavel`). |
| Média | Perfil importado/CLI com `"aplicar": null` ou ids nulos gerava `NullReferenceException` com mensagem técnica; sem limite de itens e nomes sem sanitização. | Corrigido: `Normalizar` (listas nulas, ids vazios/longos, máx. 2000 ids, nome/descrição sem caracteres de controle e truncados em 200). Tamanho máximo de 1 MB também no `Carregar`. |
| Baixa | O comando `exportarRelatorio` aceitava qualquer pasta absoluta enviada pela SPA. | Corrigido: só pastas escolhidas no diálogo do host (ou a pasta padrão). |
| Baixa | CSP sem `object-src`, `base-uri`, `form-action`, `frame-ancestors`; mensagens do WebView2 sem checagem de origem; `BeginInvoke` após fechar a janela podia lançar exceção. | Corrigido. |
| Baixa | `factory_backup.json` com `"entradas": null` derrubava a leitura; registro de apps removidos corrompido era sobrescrito em silêncio. | Corrigido: leitura tolerante; cópia `.corrompido` do registro antes de regravar. O backup de fábrica corrompido continua sendo preservado e bloqueia a operação (comportamento intencional). |
| Info | Mensagem "vazio ou grande demais" do importar perfil não era traduzida em um dos caminhos. | Corrigido. |

## Verificado sem problemas

- SPA: nenhum uso de `innerHTML`, `eval`, `new Function` ou `insertAdjacentHTML`; todo texto do catálogo/Windows entra como nó de texto.
- i18n da SPA: 638 chaves idênticas em pt-BR, en e es, sem chaves usadas ausentes nem órfãs, placeholders coerentes (coberto por testes existentes).
- `abrirLink`: a SPA envia só uma chave; as URLs são fixas no host. `abrirArquivo`/`revelarArquivo` só atuam em arquivos gerados pelo próprio app. Remoção de apps: nome validado por regex, via `-EncodedCommand`; reinstalação só a partir de `WindowsApps`.
- Gravação atômica do backup (arquivo temporário, flush, `File.Replace`) e rollback automático em falha parcial.
- READMEs, versão (csproj, manifesto) e contagem de 154 ajustes consistentes.

## Ajustes novos de privacidade/interface (validação)

As chaves de registro dos ajustes novos (políticas do Edge `HubsSidebarEnabled`, `Microsoft365CopilotChatIconEnabled`, `ComposeInlineEnabled`, `EdgeShoppingAssistantEnabled`, `MetricsReportingEnabled`, `PersonalizationReportingEnabled`, `UserFeedbackAllowed`; políticas do Paint `DisableCocreator`/`DisableGenerativeFill`/`DisableImageCreator`; `WindowsNotepad\DisableAIFeatures`; `Windows.SystemToast.Suggested\Enabled`; `RightCompanionToggledOpen`; `System.IsPinnedToNameSpaceTree` na CLSID de Rede) coincidem com as usadas por projetos públicos equivalentes e com a documentação de políticas conhecida. Todos já declaram no texto "o que não faz" que, em versões sem a política/chave, nada muda (e o item de Rede avisa que algumas versões do Explorador a ignoram). Não foram testados em todas as builds do Windows 10/11 nesta revisão: a coluna de estado do catálogo mostra o valor real lido, então um ajuste sem efeito aparece como aplicado sem mudar a interface.

## Recomendações (não aplicadas por serem arriscadas ou ambíguas)

1. Chaves de backup compartilhadas por mais de um ajuste: reverter um ajuste restaura o valor de fábrica e pode desativar outro que usa a mesma chave. Requer decisão de design (contagem de referências por chave).
2. Validar os ajustes novos de interface/privacidade em Windows 10 22H2, 11 23H2 e 24H2/25H2, edições Home e Pro, e em notebook, com captura antes/depois.
3. Assinar digitalmente o executável (reduz o aviso do SmartScreen) e publicar o hash também em arquivo `.sha256` na release.
4. Cobrir a camada `Bridge`/`MainForm` (WebView2) com teste de integração ou de interface; hoje só o núcleo é testado.
5. `SPEC_TOSCO.md` ainda usa o nome antigo "Tosco Optimizer" (documento histórico de especificação); renomear ou marcar como histórico.

## Não verificado

Execução real do aplicativo (exige administrador), comportamento do WebView2 em tempo de execução, efeito dos ajustes em builds específicas do Windows e coleta de hardware em notebooks.
