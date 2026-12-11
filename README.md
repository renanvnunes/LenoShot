# LenoShot

Captura de tela minimalista para Linux (X11) e Windows 10/11. Selecione uma área, anote na hora e copie, salve, fixe na tela ou grave em vídeo — tudo em uma única sobreposição, sem abrir um editor separado.

Feito com [Avalonia](https://avaloniaui.net/) e .NET 10, compilado com Native AOT (inicia rápido e usa pouca memória).

## Como funciona

Aperte o atalho (padrão: **Print**), arraste para selecionar a área e use a barra de ferramentas que aparece junto da seleção.

![Demonstração: selecionar, anotar e copiar](docs/images/demo.gif)

A barra traz as anotações, as cores, desfazer, captura com rolagem, extrair texto, fixar na tela, sombra, gravação, salvar e copiar. Cada ferramenta tem um atalho de uma letra (passe o mouse sobre o botão para ver).

![Seleção de área com barra de anotações](docs/images/capture.png)

## Recursos

### Captura

- **Captura de área** em um ou mais monitores, com a imagem congelada enquanto você seleciona.
- **Copiar ou salvar** com um clique (`Enter` / `Ctrl+C` copia, `Ctrl+S` salva), com notificação opcional.
- **Captura com atraso** (ex.: 5 segundos) para abrir menus e tooltips antes de capturar.
- **Captura com rolagem** para páginas e janelas longas, emendando tudo em uma única imagem.

### Anotações

Caneta, linha, setas, retângulos, elipses, marcadores numerados, marca-texto, texto, **pixelizar** e **desfocar** (para esconder dados sensíveis), com paleta de cores, espessura e desfazer. `Delete` apaga todas as marcações.

### Fixar na tela

Aperte **F** (ou o botão de alfinete) e a captura vira uma janela sempre por cima das outras, ótima para comparar ou copiar algo de uma tela para outra. Arraste para mover, use a roda do mouse para mudar o tamanho e feche com `Esc`, duplo clique ou botão direito.

![Fixar a captura na tela, mover e redimensionar](docs/images/pin.gif)

### Sombra e cantos arredondados

O botão de moldura aplica uma sombra suave e cantos arredondados à captura, com prévia ao vivo. O app lembra o arredondamento e a intensidade escolhidos.

![Sombra e cantos arredondados com prévia](docs/images/shadow.gif)

### Extrair texto (OCR)

Aperte **X** para reconhecer o texto da área selecionada. O resultado abre já selecionado, pronto para copiar, com atalhos de limpeza: **só números**, **uma linha**, **MAIÚSCULAS**, **minúsculas** e **voltar ao original** (aplicam à seleção ou ao texto inteiro).

![Extrair texto da tela e limpar o resultado](docs/images/ocr.gif)

Usa o [Tesseract](https://github.com/tesseract-ocr/tesseract): no Windows ele já vai no instalador; no Linux é instalado junto do pacote `.deb` (`tesseract-ocr` e `tesseract-ocr-por`).

### Conta-gotas

Pela bandeja ou com `LenoShot pick-color`: a tela congela e uma lupa de pixels mostra a cor sob o cursor. Clique para copiar; `Tab` alterna entre **HEX**, **RGB** e **HSL**; a roda do mouse muda o zoom e as setas movem 1 pixel.

![Conta-gotas com lupa e troca de formato](docs/images/color-picker.gif)

### Gravação de tela

Grava a área selecionada (tecla **V**) em MP4, WebM ou GIF, com microfone, áudio do PC e **câmera** sobreposta (em retângulo ou círculo). Durante a gravação dá para pausar, aplicar **zoom** (lupa que segue o mouse) e **desenhar ao vivo** sobre a tela.

![Gravação com zoom e desenho ao vivo](docs/images/recording.gif)

### Editor de vídeo

Ao parar a gravação, o vídeo abre no editor (também dá para abrir qualquer vídeo com `LenoShot edit-video`):

- **Cortar** o início e o fim pelas alças da linha do tempo.
- **Selecionar trechos** para **mudar a velocidade** (0,5× a 4×) ou **remover**; os trechos continuam editáveis depois.
- **Anotar** com caneta, retângulo, seta, texto, desfoque e pixelização, cada anotação com seu tempo na tela (arraste a barra dela para ajustar).
- **Exportar** em MP4, WebM ou GIF, em 480p a 1080p ou no tamanho original, com ou sem áudio — ou descartar a gravação.

![Editor de vídeo: cortar, acelerar um trecho, anotar e exportar](docs/images/video-editor.gif)

### Histórico

As últimas capturas salvas ficam a um clique, na bandeja ou com `LenoShot history`: copiar, editar, abrir a pasta ou excluir.

![Histórico de capturas](docs/images/history.png)

### Imagens no gerenciador de arquivos

- **Editar qualquer imagem** com as mesmas ferramentas de anotação: pelo botão direito do mouse no gerenciador de arquivos ("LenoShot → Editar com LenoShot") ou pela bandeja (escolher um arquivo ou colar a imagem copiada). Fotos grandes abrem ajustadas à janela e são salvas em resolução cheia, como cópia `-editada` ao lado do original.
- **Converter imagens** pelo botão direito: um menu circular aberto no mouse converte para PNG, JPG, WebP, AVIF, GIF, BMP, TIFF ou ICO, como cópia ao lado do original (funciona com vários arquivos selecionados).
- **Copiar como Base64** pelo botão direito: copia a imagem como data URI (`data:image/png;base64,…`), pronta para HTML e CSS.

![Menu circular de conversão de imagens](docs/images/convert.gif)

O menu do botão direito aparece no Nautilus (submenu "LenoShot"; com o pacote `python3-nautilus`, ou em "Scripts" sem ele; na primeira vez o app pergunta se pode reiniciar o Nautilus), no Nemo, no Dolphin e no Explorer do Windows (no Windows 11, em "Mostrar mais opções"). Em qualquer gerenciador, o LenoShot também aparece em "Abrir com". Dá para desligar em Configurações → Imagens.

### Sempre à mão

Fica na **bandeja** do sistema, pronto para o atalho, e pode iniciar junto com a sessão.

## Configurações

Cor do app, atalho de captura, atraso, pastas de destino (imagens e vídeos), gravação (quadros por segundo, câmera, microfone), integração com o gerenciador de arquivos, atualização automática e início com o sistema.

![Janela de configurações](docs/images/settings.png)

## Instalação

### Linux

Gere o pacote `.deb` e instale:

```bash
packaging/build-deb.sh
sudo apt install ./dist/lenoshot_*_amd64.deb
```

Dependências principais: `ffmpeg` e `pulseaudio-utils` (gravação), além de bibliotecas X11 (`libx11-6`, `libxtst6`, `libxinerama1`, ...), todas instaladas pelo `apt`. O OCR usa `tesseract-ocr` e `tesseract-ocr-por`, recomendados pelo pacote.

### Windows

Gere o instalador `.exe` e instale:

```powershell
winget install JRSoftware.InnoSetup   # só na primeira vez
powershell -ExecutionPolicy Bypass -File packaging/build-windows.ps1 -Installer -NoAot
.\dist\LenoShot_<versão>_win-x64-setup.exe
```

O instalador sai em `dist/LenoShot_<versão>_win-x64-setup.exe`, junto com uma pasta e um `.zip` (versão portátil: basta abrir o `LenoShot.exe`).

Variações do comando:

- **Sem `-NoAot`:** compila com Native AOT (executável menor e mais rápido), mas precisa das ferramentas de C++ do Visual Studio.
- **Sem `-Installer`:** gera só a pasta e o `.zip`, sem o Inno Setup.
- **Com `-NoFfmpeg`:** não inclui o ffmpeg (pacote bem menor, mas a gravação de tela depende de o usuário instalá-lo).
- **Com `-NoTesseract`:** não inclui o Tesseract (o "Extrair texto" pede ao usuário que o instale).

O instalador não pede administrador (instala em `%LOCALAPPDATA%\Programs\LenoShot`), cria o atalho no menu Iniciar, oferece iniciar com o Windows e aparece em "Aplicativos instalados" com desinstalador. Ao atualizar ou desinstalar, ele fecha o LenoShot se estiver aberto. Aceita os parâmetros silenciosos do Inno Setup (`/VERYSILENT`, `/TASKS=autostart`).

As ferramentas de C++ do Native AOT vêm com o Visual Studio (carga de trabalho "Desenvolvimento para desktop com C++"). Sem elas, `-NoAot` gera um executável único autocontido.

O ícone do `.exe` e do instalador fica em `packaging/LenoShot.ico`. Se o desenho do ícone mudar, gere de novo com `LenoShot --export-ico packaging/LenoShot.ico`.

O ffmpeg (usado na gravação de tela) já vai junto no instalador e no `.zip`: o script baixa o build "essentials" do [Gyan](https://www.gyan.dev/ffmpeg/builds/) uma vez, guarda em `dist/cache` e confere o SHA256. A licença dele (GPL) vai junto, como `ffmpeg-LICENSE.txt`. Com `-NoFfmpeg` ele fica de fora, e aí é preciso instalar à parte (`winget install Gyan.FFmpeg`).

Diferenças no Windows:

- O atalho **Print** funciona mesmo com a Ferramenta de Captura do Windows 11 ativada: o LenoShot fica com a tecla.
- Os atalhos ficam nas configurações do app (`%APPDATA%\LenoShot\settings.json`), não no sistema.
- O áudio do PC na gravação usa um dispositivo de loopback ("Mixagem estéreo" ou similar), que precisa estar ativado nas configurações de som. Sem ele, a gravação segue sem esse áudio, com um aviso.

## Uso pela linha de comando

```bash
LenoShot capture             # captura uma área
LenoShot capture --delay 5   # captura após 5 segundos
LenoShot pick-color          # conta-gotas
LenoShot history             # histórico de capturas
LenoShot settings            # abre as configurações
LenoShot about               # abre a tela Sobre
LenoShot quit                # encerra o app

LenoShot edit-image foto.jpg          # abre a imagem no editor (sem arquivo: escolhe um)
LenoShot paste-image                  # abre no editor a imagem copiada
LenoShot convert-image a.png b.png    # menu circular de conversão
LenoShot copy-base64 logo.png         # copia como data URI
LenoShot edit-video video.mp4         # abre o vídeo no editor

LenoShot record-pause        # durante a gravação: pausa / continua
LenoShot record-zoom         # liga / desliga o zoom no mouse
LenoShot record-draw         # liga / desliga o desenho ao vivo
LenoShot record-stop         # para e abre o editor
LenoShot record-cancel       # descarta a gravação
```

Se o LenoShot já estiver rodando, o comando é repassado à instância existente.

## Desenvolvimento

Requer o SDK do .NET 10.

```bash
dotnet run --project LenoShot
```

```
LenoShot/     código do app (projeto Avalonia)
              Capture/Platform.cs escolhe X11 (Linux) ou Win32 (Windows)
packaging/    scripts que geram o .deb e o pacote/instalador do Windows
docs/images/  imagens e GIFs deste README
docs/demo/    roteiros que geram essas imagens
```

### Regravar as demonstrações

Os GIFs e capturas deste README são gerados por script, numa tela virtual (Xvfb) com um painel fictício: nada aparece no seu monitor e o app roda isolado (configuração, D-Bus e pastas próprios), sem tocar no LenoShot instalado nem nas configurações do sistema.

```bash
sudo apt install xvfb xdotool ffmpeg python3-pil python3-gi gir1.2-gtk-3.0 openbox
docs/demo/record.sh              # todas as cenas → docs/images/
docs/demo/record.sh ocr pin      # só algumas (nomes em docs/demo/scenes/)
```

Cada cena é um roteiro curto em `docs/demo/scenes/` (mouse e teclado via `xdotool`). Ao mudar a interface, ajuste as coordenadas do roteiro e rode de novo.

## Licença

[MIT](LICENSE) © 2026 Renan Nunes
