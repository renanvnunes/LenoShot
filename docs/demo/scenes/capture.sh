# Seleção com anotações e a barra de ferramentas completa (imagem estática).
lenoshot capture; sleep 1.2
drag 130 135 650 525 0.1 0.4; sleep 0.5
key r; drag 143 267 390 297 0.1 0.3; sleep 0.3
key d; drag 213 238 470 262 0.1 0.3; sleep 0.3
key a; drag 600 225 505 300 0.1 0.3; sleep 0.3
key n; for x in 182 266 350; do click_at $x 458 0.1; sleep 0.2; done
glide 689 553 0.3; sleep 1.5                                           # dica do botão "Fixar na tela"
shot "$IMAGES/capture.png"
echo "  capture.png" >&2
