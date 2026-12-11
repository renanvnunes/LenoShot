# Fixar a captura na tela: arrastar, redimensionar com a roda e fechar com o botão direito.
rec_start pin
glide 690 160 0.4
lenoshot capture; sleep 1.2
drag 678 148 1137 552 0.3 0.9; sleep 0.5
key f; sleep 1.2                                                     # Fixar na tela
drag 900 360 560 330 0.4 1.1; sleep 0.5
for _ in 1 2 3 4; do xdotool click 5; sleep 0.15; done; sleep 0.6   # menor
for _ in 1 2; do xdotool click 4; sleep 0.15; done; sleep 1.2       # maior
glide 560 330 0.3; xdotool click 3; sleep 1.2                         # fechar (botão direito)
rec_stop
to_gif "$DEMO_REC" "$IMAGES/pin.gif" 0.6
