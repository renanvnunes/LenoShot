#!/usr/bin/env bash
# Grava as demonstrações do README numa tela virtual (Xvfb), sem mexer na tela de verdade.
#
#   docs/demo/record.sh                 # todas as cenas
#   docs/demo/record.sh ocr pin         # só algumas (nomes em docs/demo/scenes/*.sh)
#
# Saída: docs/images/<cena>.gif (ou .png nas cenas estáticas); o editor de vídeo também gera
# .work/video-editor.mp4, para anexar numa issue/PR do GitHub (lá o MP4 vira player).
# Requer: Xvfb, xdotool, ffmpeg, dbus-daemon, python3-pil, python3-gi (GTK 3) e o SDK do .NET 10.
# Opcional: openbox (para arrastar a janela de "Fixar na tela").
#   sudo apt install xvfb xdotool ffmpeg python3-pil python3-gi gir1.2-gtk-3.0 openbox
# Variáveis opcionais:
#   DEMO_APP=/caminho/LenoShot   usa um executável já compilado (senão compila em .work/app)
#   DEMO_TOOLS=<pasta>           Xvfb/xdotool extraídos de .deb (dpkg -x) em vez de instalados
#   DEMO_OUT=<pasta>             grava os GIFs em outra pasta (para revisar antes de trocar)
#   DEMO_KEEP=1                  mantém as gravações brutas em .work/
set -euo pipefail

DEMO_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(cd "$DEMO_DIR/../.." && pwd)"
IMAGES="${DEMO_OUT:-$ROOT/docs/images}"
export DEMO_WORK="${DEMO_WORK:-$DEMO_DIR/.work}"
mkdir -p "$DEMO_WORK" "$IMAGES"

if [[ -n "${DEMO_TOOLS:-}" ]]; then
  export PATH="$DEMO_TOOLS/usr/bin:$PATH"
  export LD_LIBRARY_PATH="$DEMO_TOOLS/usr/lib/x86_64-linux-gnu${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
fi
for tool in Xvfb xdotool ffmpeg dbus-daemon python3; do
  command -v "$tool" >/dev/null || { echo "Falta '$tool'. Instale: sudo apt install xvfb xdotool ffmpeg" >&2; exit 1; }
done

if [[ -z "${DEMO_APP:-}" ]]; then
  echo "Compilando o LenoShot..."
  dotnet build "$ROOT/LenoShot/LenoShot.csproj" -c Release -o "$DEMO_WORK/app" -v quiet -nologo >/dev/null
  export DEMO_APP="$DEMO_WORK/app/LenoShot"
fi
export DEMO_APP

# Tira os quadros quase pretos: no Xvfb (sem compositor) a sobreposição de captura aparece
# preta por um instante antes de desenhar a tela congelada. A interface escura do editor de
# vídeo fica bem acima do limite (brilho médio > 40).
DROP_BLACK="signalstats,metadata=select:key=lavfi.signalstats.YAVG:value=25:function=greater,setpts=N/30/TB"

# GIF otimizado: paleta própria por clipe, 15 qps, 960 px de largura (ou o recorte pedido).
# to_gif <entrada.mp4> <saida.gif> [corte_ini_s] [crop w:h:x:y]
to_gif() {
  local in=$1 out=$2 start=${3:-0} crop=${4:-}
  local vf="$DROP_BLACK,fps=15"
  [[ -n "$crop" ]] && vf="crop=$crop,$vf"
  vf="$vf,scale='min(960,iw)':-1:flags=lanczos,split[a][b];[a]palettegen=max_colors=192:stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=3:diff_mode=rectangle"
  ffmpeg -loglevel error -y -ss "$start" -i "$in" -vf "$vf" -loop 0 "$out"
  printf '  %-28s %s\n' "$(basename "$out")" "$(du -h "$out" | cut -f1)"
}
# MP4 leve para o GitHub (arrastar para uma issue/PR gera o link do player).
to_mp4() {
  local in=$1 out=$2 start=${3:-0}
  ffmpeg -loglevel error -y -ss "$start" -i "$in" -vf "$DROP_BLACK,scale='min(1280,iw)':-2" -r 30 \
    -c:v libx264 -preset slow -crf 26 -pix_fmt yuv420p -movflags +faststart -an "$out"
  printf '  %-28s %s\n' "$(basename "$out")" "$(du -h "$out" | cut -f1)"
}

scenes=("$@")
if ((${#scenes[@]} == 0)); then
  for f in "$DEMO_DIR"/scenes/*.sh; do scenes+=("$(basename "$f" .sh)"); done
fi

for name in "${scenes[@]}"; do
  echo "Cena: $name"
  # Cada cena roda num ambiente novo (subshell), para uma não interferir na outra.
  (
    set +eu
    rm -rf "$DEMO_WORK/home" "$DEMO_WORK/config" "$DEMO_WORK/tmp"
    source "$DEMO_DIR/env.sh"
    trap demo_stop EXIT
    demo_start
    source "$DEMO_DIR/scenes/$name.sh"
  )
done

[[ -n "${DEMO_KEEP:-}" ]] || rm -f "$DEMO_WORK"/rec-*.mp4
echo "Pronto: $IMAGES"
