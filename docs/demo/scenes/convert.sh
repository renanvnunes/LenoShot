# Menu circular de conversão (o mesmo do botão direito no gerenciador de arquivos).
cp "$DEMO_WORK/scene.png" "$HOME/Imagens/painel.png"
rec_start convert
glide 640 400 0.4; sleep 0.3
lenoshot convert-image "$HOME/Imagens/painel.png"; sleep 1.5
glide 700 360 0.5; sleep 0.5
glide 580 360 0.5; sleep 0.5
glide 708 400 0.5; sleep 0.6                                         # WebP (PNG é o formato atual)
xdotool click 1; sleep 2.5
rec_stop
to_gif "$DEMO_REC" "$IMAGES/convert.gif" 0.6
