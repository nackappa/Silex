# Silex

Um pequeno companheiro digital que vive no topo do seu monitor. Recolhido, o Silex é só uma cápsula preta com dois olhos brancos e simples (às vezes um deles fica meio fechado, em meia‑lua) que acompanham o cursor, piscam, ficam curiosos, com sono ou alegres. Quando você passa o mouse, a cápsula se expande e mostra mídia, monitoramento do PC, notas rápidas, timer e cronômetro.

Aplicativo nativo para **Windows 10 (2004+) e Windows 11**, escrito em **C# / WPF (.NET 10)**.

> **Antes chamado Notchify.** Até a versão 1.4.2 o app se chamava Notchify. Ao instalar o Silex por cima, ele substitui o Notchify e move sozinho suas notas, configurações e modelos de IA e voz para as pastas novas (`%APPDATA%\Silex` e `%LOCALAPPDATA%\Silex`), sem baixar nada de novo.

---

## Instalação e execução

**Mais fácil:** baixe o instalador (`Silex-Setup-<versão>.exe`) em [Releases](https://github.com/nackappa/Silex/releases/latest) e execute. Não precisa de administrador nem do .NET instalado. Como o instalador não tem assinatura digital, o SmartScreen do Windows pode avisar na primeira vez: clique em **Mais informações → Executar assim mesmo**.

### Opção 1: rodar a partir do código-fonte

1. Instale o SDK do .NET 10 (apenas para o seu usuário, sem administrador):
   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\setup-dotnet.ps1
   ```
   Se você já tem o SDK do .NET 10 instalado, pule este passo.
2. Compile e abra:
   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\run.ps1
   ```

### Opção 2: gerar o instalador

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1
```

O script publica uma versão independente (não exige .NET instalado) em `artifacts\publish` e, se o [Inno Setup 6](https://jrsoftware.org/isinfo.php) estiver instalado (`winget install JRSoftware.InnoSetup`), gera `artifacts\installer\Silex-Setup-1.0.0.exe`. O instalador é por usuário (sem pedido de administrador), cria atalho no menu Iniciar e oferece iniciar com o Windows.

Sem o Inno Setup, a pasta `artifacts\publish` já é uma versão portátil: basta executar `Silex.exe`.

### Outros scripts

| Script | Função |
|---|---|
| `scripts\build.ps1` | Compila a solução (`-Configuration Release` opcional) |
| `scripts\test.ps1` | Executa os testes automatizados |
| `scripts\publish.ps1` | Gera a versão independente em `artifacts\publish` |
| `scripts\make-icon.ps1` | Regera o ícone `silex.ico` a partir do desenho vetorial |

---

## Como usar

- **Passe o mouse** sobre a cápsula para expandir (ou configure para abrir com clique). Ao sair, ela recolhe após um pequeno atraso.
- **📌 Fixar** (no canto do painel) mantém o painel aberto. `Esc` recolhe.
- **IA (gratuita, no seu PC)**: a aba ✨ responde perguntas do dia a dia, explica coisas, traduz e dá ideias.
  - **Sem configurar nada:** na primeira vez que você abre a aba, o Silex baixa sozinho o modelo de IA (1,7 GB, uma única vez) e mostra o progresso. Se a internet cair, ele continua de onde parou.
  - **Grátis e privada:** depois do download funciona sem internet, sem conta e sem chave. As perguntas nunca saem do seu PC.
  - **Rápida:** usa a placa de vídeo (AMD, NVIDIA ou Intel, via Vulkan) quando há uma. Sem placa compatível, roda no processador, mais devagar.
  - **Uso:** `Enter` envia, `Shift+Enter` pula linha, ■ interrompe e 🗑 limpa a conversa. A conversa tem contexto: dá para fazer perguntas de continuação.
  - **Memória:** depois de alguns minutos sem uso, a IA sai da memória e volta em cerca de 1 segundo na próxima pergunta.
  - **Desligar:** pode ser desligada nas configurações.
- **Voz ("Silex")**: diga **"Silex"** e a pergunta numa frase só (por exemplo, *"Silex, quanto é 15% de 80?"*). O Silex responde **em voz alta sem abrir o painel**: o mascote olha para cima enquanto pensa e os olhos balançam no ritmo da voz enquanto fala. A pergunta e a resposta ficam guardadas na aba ✨ IA. Com a voz ligada, as respostas a perguntas digitadas também são lidas, e cada resposta tem um botão 🔊.
  - **Botão de microfone:** o 🎤 na aba IA faz o mesmo sem precisar dizer "Silex".
  - **Ativar:** fica desligado por padrão, porque usa o microfone; ligue em **Configurações → Voz**. Na primeira vez, o Silex baixa sozinho cerca de 570 MB de modelos de voz.
  - **Vozes:** há três vozes neurais em português do Brasil (Faber, Cadu e Jeff), com botão "Ouvir a voz" para comparar.
  - **Privacidade:** tudo roda no seu PC. O áudio do microfone é analisado na memória e nunca é gravado nem enviado. O Windows mostra o ícone de microfone em uso enquanto a função está ligada.
  - **Jogos:** em jogos e vídeos em tela cheia, ele para de ouvir sozinho.
  - **Como funciona:** um detector de palavra-chave ouve o "Silex" o tempo todo, gastando pouco processamento. O reconhecimento de fala (NVIDIA Parakeet) só roda quando alguém fala. Enquanto o Silex fala, ele não escuta, para não ouvir a si mesmo.
- **Volume**: é o volume geral do Windows, o mesmo da barra de tarefas.
  - Na aba Mídia, ao lado dos controles, há uma barra de volume e um botão de alto-falante que silencia o som. A barra também aparece quando nada está tocando.
  - Com a cápsula fechada, girar a roda do mouse sobre ela muda o volume em passos de 2% e mostra um aviso rápido.
  - O controle acompanha mudanças feitas pelo teclado ou pelo Windows e a troca de fone ou caixa de som.
  - Pode ser desligado nas configurações.
- **Energia**: o botão de desligar no topo do painel abre um menu com Reiniciar e Desligar.
  - Nada acontece com um clique só: depois de escolher, começa uma contagem de 5 segundos que dá para cancelar (ou pular com "Agora").
  - Recolher o painel ou apertar `Esc` também cancela.
  - Antes de desligar, notas e configurações são salvas.
  - O desligamento é o normal do Windows, não forçado: apps com algo sem salvar ainda podem perguntar.
  - O botão pode ser ocultado nas configurações.
- **Botão direito** no notch (aberto ou fechado) faz ele subir e esconder, deixando só a beiradinha no topo da tela.
  - Passar o mouse na beirada mostra um pouco mais dela.
  - Clique, esquerdo ou direito, traz ele de volta.
  - Abrir pela bandeja também traz de volta.
  - Avisos (como o fim do timer) ainda descem para aparecer.
  - O estado fica salvo ao reiniciar.
- **Clique nos olhos** no painel aberto para cumprimentar o mascote.
- **Ícone na bandeja**: clique para abrir/fechar o painel; botão direito para nova nota, fixar, configurações e sair.
- **Notas**: `+` no topo do painel cria uma nota na hora. No painel de notas, `Ctrl+N` cria, `Ctrl+F` pesquisa e `Enter` no título pula para o texto. Tudo é salvo sozinho.
- **Letras**:
  - **Abrir:** o botão de letra (ícone de linhas com nota musical), ao lado do título na aba Mídia, troca os detalhes da faixa pela letra.
  - **Sincronizada:** quando a letra tem marcação de tempo, a linha atual fica em destaque e a lista rola sozinha acompanhando a música. Clicar numa linha leva a música até ela, se o player permitir.
  - **Sem sincronização:** quando só há a letra simples, ela aparece numa lista que você rola com o mouse.
  - **Lembrada:** o Silex guarda se a letra estava aberta da última vez.
- **Timer**: digite minutos/segundos ou use a roda do mouse sobre os números; atalhos de 1, 5, 10 e 25 min. Ao terminar, o mascote se assusta, a cápsula mostra um aviso, toca um som e aparece uma notificação do Windows (cada um configurável).
- Abrir o Silex de novo (atalho/exe) enquanto ele já roda apenas abre o painel.

---

## O mascote

Os olhos seguem a imagem de referência: **duas formas brancas lisas** sobre a cápsula preta. Normalmente os dois ficam abertos e redondos; de vez em quando um deles fica semicerrado, em meia‑lua, por alguns segundos. Não há pupilas, íris, pálpebras, cílios nem contornos: toda a personalidade vem de pequenas mudanças de forma, posição, escala e inclinação.

Cada olho é uma única forma: uma elipse cujas metades de cima e de baixo têm alturas independentes. Com as duas metades iguais, o olho é redondo. Com a de cima quase zerada, vira a meia‑lua de topo reto. Com a de baixo quase zerada, vira uma cúpula (o olho feliz). Achatando as duas, o olho vira uma fresta fina (sono).

| Expressão | Formas |
|---|---|
| Normal | os dois olhos abertos e redondos |
| Meio fechado | de vez em quando (a cada 15–40 s, por 2–6 s) um olho vira meia‑lua, como na referência; pode ser desligado nas configurações |
| Curiosa | um olho cresce e sobe, o outro fica um pouco menor e inclinado (cursor se aproximando) |
| Atenta | as duas formas ficam mais altas, mais próximas e um pouco mais acima (cursor sobre a cápsula, avisos) |
| Surpresa | os dois olhos ficam redondos (timer concluído, com um pequeno tremor; cursor muito rápido; ao acordar) |
| Feliz | cúpulas de base reta, com os lados internos levantados (música começou, cumprimento, clique nos olhos) |
| Descansando | os dois olhos viram meias‑luas semicerradas (enquanto ouve música; balança com os graves **do áudio real**) |
| Sonolenta → dormindo | as formas achatam e depois viram frestas que "respiram" devagar (PC ocioso por 1,5 → 4 min) |

**Movimento.**
- **Piscar:** as próprias formas encolhem na altura até quase sumir e voltam com uma curva rápida para fechar e lenta para abrir. Os intervalos são aleatórios, com piscadas duplas de vez em quando.
- **Cursor:** o rosto inteiro desliza alguns pixels na direção do mouse e se inclina levemente para ele. O olho do lado para onde ele olha fica um pouco maior, como se a cabeça virasse, e o segundo olho acompanha com um pequeno atraso.
- **Vida:** há uma respiração lenta e cada olho tem um leve desvio aleatório próprio, então os dois nunca se movem em sincronia perfeita.
- **Transições:** toda mudança de expressão é feita por molas suaves (`MotionTokens.EyeShape`) e mais lentas quando o mascote está sonolento.

**Adicionando comportamentos:** implemente `IMascotBehavior` (prioridade + intenção: expressão, direção do olhar, pulo, tremor) e registre com `MascotBrain.Register(...)`. Novas expressões são entradas em `ExpressionLibrary`: duas `EyeShape` (largura, altura de cima, altura de baixo, deslocamento e rotação).

## Animações

Todas as animações partem de um sistema central:

- **`Silex.Core/Animation/MotionTokens.cs`**: as molas (frequência e amortecimento) da cápsula, dos olhos e do olhar, as durações-padrão e as curvas de *easing*.
- **`Silex.App/UI/Motion.cs`**: aplica esses valores na interface WPF e respeita a configuração "velocidade das animações".

Só são animadas opacidade e transformações, que a GPU compõe sem refazer o layout.

| Parte | O que acontece |
|---|---|
| Cápsula | expande e recolhe com molas físicas (elástica ao abrir, quase sem quique ao fechar); incha levemente quando o cursor passa sobre ela recolhida |
| Painel | o conteúdo é revelado pela própria cápsula, com fade, leve escala e deslize; a página entra um instante depois da cápsula |
| Abas | um indicador desliza até a aba escolhida; as páginas trocam com fade e deslize na direção da navegação |
| Música | a capa entra com um "pop" elástico ao trocar de faixa; título e artista fazem fade; a barra de progresso desliza continuamente; o visualizador usa o áudio real com ganho automático e um impulso nas batidas; na letra, a linha atual acende e a lista desliza até ela |
| Sistema | os números contam suavemente até o novo valor; os gráficos rolam em vez de saltar; as barras deslizam |
| Notas | as notas novas entram na lista com fade e deslize; trocar de nota faz fade do editor; o selo "✓ Salvo" aparece a cada gravação automática; ao excluir, o botão se expande em "Confirmar?" e a nota sai deslizando |
| Timer | ao iniciar, a contagem entra com fade; os dígitos se acomodam suavemente a cada segundo; o aviso de fim desliza a partir do mascote |
| Botões | o destaque aparece com fade ao passar o mouse; ao clicar, o botão encolhe levemente e volta com uma pequena elasticidade |

O laço de quadros continua adaptativo:
- **Algo em movimento:** atualiza a cada quadro, na taxa de atualização do monitor (60 Hz ou mais).
- **Tudo parado:** apenas uma leitura do cursor a 20 Hz, que também move a respiração do mascote.

---

## Arquitetura

```
Silex.sln
├─ src/Silex.Core          lógica pura, testável, sem WPF
│  ├─ Mascot/                 cérebro, comportamentos, expressões, piscadas
│  ├─ Animation/              molas, MotionTokens (tempos/curvas) e easing
│  ├─ Audio/                  FFT, analisador de espectro, suavização das barras
│  ├─ Notes/                  notas (CRUD, busca sem acento, fixação, persistência)
│  ├─ Timing/                 timer e cronômetro sobre relógio monotônico
│  ├─ Media/                  estimativa de posição, nomes dos players
│  ├─ Hardware/               agregação dos contadores de GPU
│  ├─ Settings/ Storage/      configurações e gravação JSON atômica
│  └─ Diagnostics/            log em arquivo
├─ src/Silex.App           aplicativo WPF
│  ├─ UI/                     cápsula (IslandWindow), painéis, configurações, tema, Motion (animações)
│  ├─ UI/Controls/            olhos, visualizador, gráficos (desenho próprio)
│  ├─ Media/                  sessões de mídia do Windows (GSMTC)
│  ├─ Audio/                  captura loopback WASAPI
│  ├─ Hardware/               CPU, RAM, GPU (PDH), AMD ADL, NVIDIA NVML, temperaturas
│  ├─ Platform/               monitores/DPI, tela cheia, iniciar com Windows, bandeja
│  ├─ Interop/                declarações Win32
│  └─ ViewModels/ Mvvm/       ligação entre serviços e interface
├─ tests/Silex.Tests       testes xUnit do núcleo
├─ installer/Silex.iss     instalador (Inno Setup)
└─ scripts/                   build, run, test, publish, installer, ícone
```

**Desempenho**

- A janela é *layered* transparente; pixels transparentes deixam os cliques passarem. Recolhida, a janela tem só ~420×70 DIP; ela cresce apenas enquanto o painel está aberto.
- Laço de animação adaptativo: quadro a quadro somente enquanto algo se move; parado, apenas uma leitura do cursor a 20 Hz.
- A captura de áudio só roda quando é usada (visualizador visível ou mascote dançando com música tocando). O monitor de hardware só amostra com a aba Sistema aberta.
- A janela usa `WS_EX_NOACTIVATE` + `WS_EX_TOOLWINDOW`: nunca rouba o foco, não aparece na barra de tarefas nem no Alt+Tab. Ela só recebe o teclado quando você clica num campo de texto, e devolve o foco à janela anterior ao recolher.
- Some automaticamente durante jogos, vídeos e apresentações em tela cheia no mesmo monitor (configurável).

**Dados** ficam em `%APPDATA%\Silex` (`settings.json`, `notes.json`, `logs\`). Gravações são atômicas (arquivo temporário + substituição). Um arquivo corrompido é preservado como `.corrupt-<data>` em vez de ser sobrescrito. A variável `SILEX_DATA_DIR` muda a pasta (modo portátil).

---

## Integrações e limitações

| Recurso | Como funciona | Limitações |
|---|---|---|
| Mídia | Global System Media Transport Controls (mesma fonte do painel de volume do Windows): Spotify, Chrome, Edge, Firefox, Media Player e qualquer app que publique sessão de mídia | Só aparece o que o app publica. Alguns sites não informam duração ou posição: nesse caso a barra de progresso fica oculta (nada é inventado). Avançar/voltar/buscar só aparecem quando o app permite |
| Letras | [LRCLIB](https://lrclib.net), banco de letras gratuito e aberto (sem conta nem chave). Só é consultado quando a letra está aberta, enviando apenas título, artista, álbum e duração da faixa. Cada faixa é buscada uma vez e o resultado fica em `%APPDATA%\Silex\lyrics-cache`; "não encontrada" é lembrado por um dia. Pode ser desligado nas configurações | Depende do acervo do LRCLIB: faixas raras podem não ter letra ou só ter a versão sem sincronização. Em vídeos do navegador o título nem sempre é o nome da música; o app tenta separar "Artista - Música" e remove "(Official Video)", "Remastered" etc., mas pode não encontrar. Precisa de internet na primeira vez |
| IA local | [LLamaSharp](https://github.com/SciSharp/LLamaSharp) (llama.cpp) com o modelo [Qwen3 1.7B](https://huggingface.co/Qwen/Qwen3-1.7B-GGUF) (licença Apache 2.0), baixado do repositório oficial no Hugging Face, numa versão fixa e conferida por hash SHA-256. Fica em `%LOCALAPPDATA%\Silex\models` | É um modelo pequeno: ótimo para perguntas simples, mas pode errar fatos específicos, datas e contas longas. Não sabe de notícias recentes, porque não acessa a internet. O primeiro uso precisa de internet e de 1,7 GB livres. Enquanto responde, usa bastante a placa de vídeo ou o processador |
| Voz | [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) (Apache 2.0): detecção de voz Silero VAD (MIT), detector de palavra-chave zipformer (Apache 2.0), reconhecimento de fala NVIDIA Parakeet TDT 0.6B v3 (CC-BY-4.0) e vozes neurais Piper pt-BR (dados CC0). Baixados dos releases oficiais, em versões fixas e conferidas por hash. Ficam em `%LOCALAPPDATA%\Silex\models\voice` | O "Silex" é uma palavra incomum e às vezes não é reconhecido, principalmente dito sozinho, com pausa antes da pergunta. Falar tudo numa frase só ou usar o botão 🎤 é mais garantido. O Silex não diferencia a sua voz da de outras pessoas. Contas e números ditos em voz alta às vezes são transcritos errado ("vinte e três" pode virar "20 e 3") |
| Visualizador | Captura loopback WASAPI do dispositivo de saída padrão + FFT de 2048 pontos (janela Hann, bandas logarítmicas) | Reflete todo o som do sistema, não só o player. Segue a troca de dispositivo padrão |
| CPU / RAM | `GetSystemTimes`, `GlobalMemoryStatusEx` | — |
| GPU (uso) | Contadores "GPU Engine" do Windows, agregados como no Gerenciador de Tarefas; fallback pela API do fabricante | — |
| Temperatura GPU | AMD: ADL (`atiadlxx.dll`, sensor *edge*). NVIDIA: NVML (`nvml.dll`). Ambos vêm com o driver, sem administrador | GPUs Intel integradas não expõem temperatura sem driver de kernel |
| Temperatura CPU | 1) Se o **LibreHardwareMonitor** ou o OpenHardwareMonitor estiver aberto, usa os sensores exatos dele via WMI. 2) Senão, a zona térmica ACPI do Windows | O Windows não expõe a temperatura real dos núcleos sem um driver de kernel. A zona ACPI é uma aproximação, e alguns PCs não a têm (mostra "—"). A fonte aparece ao passar o mouse sobre o valor. Para leitura exata, deixe o LibreHardwareMonitor rodando |
| Rede / disco | `NetworkInterface` (todas as interfaces ativas), `DriveInfo` (discos fixos) | — |
| Notificações | O mascote olha para o painel nos eventos do próprio Silex (timer, troca de faixa). O aviso do timer usa uma notificação padrão do Windows | Apps comuns (não empacotados) não podem ler as notificações de outros apps no Windows; por isso o mascote não reage a elas |
| Desfoque | A cápsula é preta, com opacidade ajustável | O WPF não combina desfoque acrílico real com janelas de formato livre; preferi uma cápsula sólida e nítida a um desfoque retangular |
| Fontes | SF Pro Display/Text se estiverem instaladas, senão Inter, senão Segoe UI Variable | Nenhuma fonte é distribuída com o app |

---

## Testes

```powershell
powershell -ExecutionPolicy Bypass -File scripts\test.ps1
```

Cobrem: comportamentos e expressões do mascote, piscadas, seguir o cursor, sono/despertar, reações; molas; FFT e analisador de espectro com sinais sintéticos; suavização das barras; notas (CRUD, persistência, ordenação, busca sem acentos, arquivo corrompido); timer e cronômetro com relógio simulado; estimativa de posição da mídia; agregação de GPU; formatação; configurações.

As integrações com o Windows (mídia, áudio, sensores) dependem do hardware e são verificadas rodando o app.
