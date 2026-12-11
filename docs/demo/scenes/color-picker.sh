# Conta-gotas: lupa de pixels, troca de formato (Tab) e cópia da cor.
rec_start color-picker
glide 300 380 0.3
lenoshot pick-color; sleep 1.0
glide 182 458 0.8; sleep 0.8
glide 266 458 0.5; sleep 0.6
glide 350 458 0.5; sleep 0.5
key Tab; sleep 0.9                                                   # RGB
key Tab; sleep 0.9                                                   # HSL
for _ in 1 2 3; do xdotool click 4; sleep 0.2; done; sleep 0.6      # zoom da lupa
glide 434 458 0.5; sleep 0.6
key Tab; sleep 0.6                                                   # volta ao HEX
xdotool click 1; sleep 2                                             # copia
rec_stop
to_gif "$DEMO_REC" "$IMAGES/color-picker.gif" 0.6
