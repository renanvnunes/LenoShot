# Janela de configurações (imagem estática, recortada na janela). Reabre o app com pastas típicas
# (/home/usuario) para a imagem não mostrar os caminhos temporários da demonstração.
demo_stop
DEMO_SAVE_FOLDER=/home/usuario/Imagens/LenoShot DEMO_VIDEO_FOLDER=/home/usuario/Vídeos/LenoShot demo_start
lenoshot settings; sleep 2.5
glide 1200 780 0.1
shot "$DEMO_WORK/settings-full.png"
eval "$(xdotool getactivewindow getwindowgeometry --shell)"            # a janela nova tem o foco
ffmpeg -loglevel error -y -i "$DEMO_WORK/settings-full.png" -vf "crop=$WIDTH:$HEIGHT:$X:$Y" "$IMAGES/settings.png"
echo "  settings.png (${WIDTH}x${HEIGHT})" >&2
