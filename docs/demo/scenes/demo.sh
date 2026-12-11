# Fluxo principal: selecionar uma área, anotar (retângulo, seta, marcadores, desfoque) e copiar.
rec_start demo
glide 150 150 0.5
lenoshot capture; sleep 1.2
drag 130 135 650 525 0.3 1.0; sleep 0.6
key r; sleep 0.3; drag 143 267 390 297 0.5 0.6; sleep 0.4           # retângulo no total
key d; sleep 0.3; drag 213 238 470 262 0.5 0.6; sleep 0.5           # desfoca o nome do cliente
key a; sleep 0.3; drag 600 225 505 300 0.5 0.6; sleep 0.4           # seta para o rastreio
key n; sleep 0.3
for x in 182 266 350; do click_at $x 458 0.35; sleep 0.25; done      # marcadores numerados
sleep 0.6; glide 833 553 0.6; sleep 0.4; xdotool click 1             # copiar
sleep 2.2
rec_stop
to_gif "$DEMO_REC" "$IMAGES/demo.gif" 0.6
