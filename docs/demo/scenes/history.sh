# Histórico: algumas capturas salvas e a janela listando todas (imagem estática, recortada na janela).
for area in "130 135 650 525" "678 148 1137 552" "140 380 570 525"; do
  lenoshot capture; sleep 1.2
  drag $area 0.1 0.3; sleep 0.4
  key ctrl+s; sleep 1.5
done
lenoshot history; sleep 2.5
glide 640 300 0.2; sleep 0.8
shot "$DEMO_WORK/history-full.png"
eval "$(xdotool getactivewindow getwindowgeometry --shell)"            # a janela nova tem o foco
ffmpeg -loglevel error -y -i "$DEMO_WORK/history-full.png" -vf "crop=$WIDTH:$HEIGHT:$X:$Y" "$IMAGES/history.png"
echo "  history.png (${WIDTH}x${HEIGHT})" >&2
