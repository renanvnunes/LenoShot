# Ambiente isolado das demonstrações: tela virtual (Xvfb), D-Bus próprio e HOME/configuração
# temporários. Nada aparece no monitor nem conversa com o LenoShot ou o Nautilus da sessão real.
# Uso: source env.sh  (depois: demo_start, os comandos de cada demo e demo_stop)

DEMO_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
: "${DEMO_WORK:=$DEMO_DIR/.work}"          # HOME falso, config, gravações brutas
: "${DEMO_APP:?defina DEMO_APP com o executável do LenoShot compilado}"
: "${DEMO_DISPLAY:=:99}"
: "${DEMO_SIZE:=1280x800}"
# Xvfb/xdotool podem vir de uma extração local (sem sudo): DEMO_TOOLS=<pasta com usr/bin e usr/lib>.
if [[ -n "${DEMO_TOOLS:-}" ]]; then
  export PATH="$DEMO_TOOLS/usr/bin:$PATH"
  export LD_LIBRARY_PATH="$DEMO_TOOLS/usr/lib/x86_64-linux-gnu${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
  # Temas do openbox extraído (sem nenhum tema ele encerra ao iniciar).
  export XDG_DATA_DIRS="$DEMO_TOOLS/usr/share:${XDG_DATA_DIRS:-/usr/local/share:/usr/share}"
fi

export DISPLAY="$DEMO_DISPLAY"
export HOME="$DEMO_WORK/home"
export XDG_CONFIG_HOME="$DEMO_WORK/config"
export XDG_DATA_HOME="$DEMO_WORK/home/.local/share"
# Socket de instância única do LenoShot: caminho curto (limite de 108 caracteres dos sockets Unix).
export XDG_RUNTIME_DIR="${DEMO_RUNTIME:-$(mktemp -d /tmp/lsdemo.XXXXXX)}"
export TMPDIR="$DEMO_WORK/tmp"                 # mutex nomeado do .NET
export XDG_SESSION_TYPE=x11
# Sem gvfs nem portal de documentos: eles montariam pastas FUSE pelo D-Bus privado.
export GIO_USE_VFS=local GTK_USE_PORTAL=0 NO_AT_BRIDGE=1
# Atalhos do GNOME: um gsettings falso (fake-bin/) responde "Print" e ignora escritas; o backend
# em memória cobre qualquer outro uso do GSettings. Nada chega ao dconf da sessão real.
export PATH="$DEMO_DIR/fake-bin:$PATH" GSETTINGS_BACKEND=memory
# Tema de cursor das janelas (GTK e Avalonia).
export XCURSOR_THEME="${XCURSOR_THEME:-Adwaita}" XCURSOR_SIZE=24
unset WAYLAND_DISPLAY SESSION_MANAGER DBUS_SESSION_BUS_ADDRESS

lenoshot() { "$DEMO_APP" "$@"; }

demo_start() {
  mkdir -p "$HOME/Imagens/LenoShot" "$HOME/Videos/LenoShot" "$XDG_CONFIG_HOME/LenoShot" "$TMPDIR"
  mkdir -p "$XDG_RUNTIME_DIR" && chmod 700 "$XDG_RUNTIME_DIR"
  cat > "$XDG_CONFIG_HOME/LenoShot/settings.json" <<EOF
{
  "SaveFolder": "${DEMO_SAVE_FOLDER:-$HOME/Imagens/LenoShot}",
  "VideoFolder": "${DEMO_VIDEO_FOLDER:-$HOME/Videos/LenoShot}",
  "FileManagerIntegration": false,
  "AutoUpdate": false,
  "LinuxShortcutInitialized": true,
  "CaptureShortcut": "Print",
  "RecordSystemAudio": false,
  "NotifyOnSave": true,
  "NotifyOnCopy": true
}
EOF
  Xvfb "$DISPLAY" -screen 0 "${DEMO_SIZE}x24" -nolisten tcp >"$DEMO_WORK/xvfb.log" 2>&1 &
  DEMO_XVFB_PID=$!
  for _ in $(seq 50); do xdotool getdisplaygeometry >/dev/null 2>&1 && break; sleep 0.1; done
  xsetroot -cursor_name left_ptr 2>/dev/null   # seta comum em vez do "X" padrão do X11
  { read -r DBUS_SESSION_BUS_ADDRESS; read -r DBUS_SESSION_BUS_PID; } \
    < <(dbus-daemon --config-file="$DEMO_DIR/dbus-session.conf" --fork --print-address=1 --print-pid=1)
  export DBUS_SESSION_BUS_ADDRESS
  # Gerenciador de janelas: a janela fixada (Fixar na tela) se move pelo WM (_NET_WM_MOVERESIZE)
  # e o foco do teclado passa a seguir a janela ativa, como num desktop de verdade.
  DEMO_WM_PID=
  if command -v openbox >/dev/null; then
    openbox --sm-disable --config-file "$DEMO_DIR/openbox-rc.xml" >"$DEMO_WORK/wm.log" 2>&1 &
    DEMO_WM_PID=$!
    sleep 0.5
  else
    echo "Aviso: sem openbox, 'Fixar na tela' não poderá ser arrastado (sudo apt install openbox)." >&2
  fi
  python3 -I "$DEMO_DIR/scene.py" "$DEMO_WORK/scene.png" ${DEMO_SIZE/x/ }
  python3 -I "$DEMO_DIR/show_scene.py" "$DEMO_WORK/scene.png" 2>/dev/null &
  DEMO_SCENE_PID=$!
  xdotool search --sync --onlyvisible --name lenoshot-demo-scene >/dev/null
  "$DEMO_APP" >"$DEMO_WORK/app.log" 2>&1 &
  DEMO_APP_PID=$!
  sleep 4
  xdotool mousemove 640 760
}

demo_stop() {
  "$DEMO_APP" quit >/dev/null 2>&1; sleep 1
  kill "$DEMO_APP_PID" "$DEMO_SCENE_PID" ${DEMO_WM_PID:+"$DEMO_WM_PID"} 2>/dev/null
  [[ -n "${DBUS_SESSION_BUS_PID:-}" ]] && kill "$DBUS_SESSION_BUS_PID" 2>/dev/null
  kill "$DEMO_XVFB_PID" 2>/dev/null
  [[ "$XDG_RUNTIME_DIR" == /tmp/lsdemo.* ]] && rm -rf "$XDG_RUNTIME_DIR"
  wait 2>/dev/null
}

# Gravação da tela virtual: rec_start <nome>; ...; rec_stop
rec_start() {
  DEMO_REC="$DEMO_WORK/rec-$1.mp4"
  ffmpeg -loglevel error -y -f x11grab -draw_mouse 1 -framerate 30 -video_size "$DEMO_SIZE" -i "$DISPLAY" \
    -c:v libx264 -preset ultrafast -crf 12 -pix_fmt yuv420p "$DEMO_REC" &
  DEMO_REC_PID=$!
  sleep 0.8
}
rec_stop() { sleep 0.6; kill -INT "$DEMO_REC_PID"; wait "$DEMO_REC_PID" 2>/dev/null; }

# Mouse "humano": move em passos suaves (ease in-out) até x y em ~dur segundos.
glide() {
  local tx=$1 ty=$2 dur=${3:-0.5}
  eval "$(xdotool getmouselocation --shell)"
  # ~40 passos por segundo: cada passo já custa alguns ms (awk + xdotool), então sem sleep extra.
  local steps=$(awk -v d="$dur" 'BEGIN{print int(d*40)}'); (( steps < 2 )) && steps=2
  local i
  for ((i = 1; i <= steps; i++)); do
    read -r x y < <(awk -v i=$i -v n=$steps -v x0=$X -v y0=$Y -v x1=$tx -v y1=$ty \
      'BEGIN{t=i/n; e=t<.5?2*t*t:1-(-2*t+2)^2/2; printf "%d %d", x0+(x1-x0)*e, y0+(y1-y0)*e}')
    xdotool mousemove "$x" "$y"
  done
}
drag() { glide "$1" "$2" "${5:-0.4}"; xdotool mousedown 1; sleep 0.1; glide "$3" "$4" "${6:-0.7}"; sleep 0.1; xdotool mouseup 1; }
click_at() { glide "$1" "$2" "${3:-0.4}"; sleep 0.12; xdotool click 1; }
key() { xdotool key "$@"; }
shot() { ffmpeg -loglevel error -y -f x11grab -video_size "$DEMO_SIZE" -i "$DISPLAY" -frames:v 1 "$1"; }
