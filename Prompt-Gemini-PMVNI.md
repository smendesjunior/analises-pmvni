# Integrar Gemini ao Editor PMVNI

Implemente a integração e teste com dados fictícios. Leia os AGENTS.md aplicáveis e preserve as alterações locais existentes.

- Editor: C:\Users\smendesjunior\OneDrive\Aplicativos IA\Editor de Relatorios PMVNI
- WinStatusBar: C:\Users\smendesjunior\OneDrive\Aplicativos IA\WinStatusBar
- Kit: C:\Users\smendesjunior\OneDrive\PMVNI\SIDNEY JUNIOR\KIT DE TREINAMENTO DE IA (PMVNI)
- Referência de modelos: C:\Users\smendesjunior\OneDrive\Downloads\modula_o_frontier_gemini_4_para_o_plugin_an_lise_pro_pmvni.html

1. Porte somente a integração Gemini do WinStatusBar. Comece por SettingsWindow.AccountConnections.cs, GeminiWebSession.cs, AntigravityCli.cs e GeminiCli.cs. Adicione o cartão Gemini em Configurações → Inteligência artificial, com seleção persistente de Conta Google ou Chave de API (Google AI Studio), teste de conexão e chave protegida pelo Windows. Passe o modo explicitamente ao executor. Confirme que o runtime autenticado pela Conta suporta arquivos, ferramentas e resultados verificáveis.
2. Adicione o terceiro botão **Analisar com o Gemini** em Novo relatório → Analisar, ao lado de ChatGPT e Claude. Reutilize seleção do processo, pedido complementar, progresso e abertura do relatório.
3. Crie `analise-google` a partir do `analise-pro` vigente em `01 - PLUGINS\plugins`. Registre no kit, instalador e atualização. Preserve as seis etapas na ordem, 28 seções, evidências, artefatos intermediários, validadores e relatório oficial.
4. Selecione automaticamente modelo e esforço por modo e etapa:

| Etapa | Conta Ultra | API com créditos | API gratuita (só testes fictícios) |
|---|---|---|---|
| prepare | Hydrogen high | Hydrogen high | Hydrogen high |
| analyze | Carbon high | Carbon high | Hydrogen xhigh |
| technical_audit | Carbon high | Carbon high | Hydrogen xhigh |
| produce | Hydrogen medium | Hydrogen medium | Hydrogen medium |
| audit | Argon high | Argon high | Hydrogen xhigh |
| final_review | Carbon high | Carbon high | Hydrogen xhigh |

Confirme o suporte aos IDs propostos `gemini-4-hydrogen`, `gemini-4-carbon` e `gemini-4-argon`, bem como os níveis de esforço e limites em cada runtime. Em analyze e technical_audit, use timeout de 2400 s na Conta e até 131072 tokens de saída pela API, conforme suporte. Se o plano da chave for desconhecido, peça a seleção do perfil de API. Se faltar suporte ou cota, pause com motivo claro e permita retomar da etapa pendente. Evite troca de modo, cobrança inesperada e redução silenciosa do esforço. Proteja as credenciais em argumentos, logs e artefatos.

5. Compile o Editor e verifique a instalação pelo kit, o roteamento das seis etapas nos três perfis, o terceiro botão, a retomada e os fluxos ChatGPT e Claude. Informe brevemente o que mudou, quais testes passaram e o que depende de validação com Conta ou API.

6. Gere a build, rode as rotinas do Recriar PC e faça as limpezas.Publique no Git hub.
