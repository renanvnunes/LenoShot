# Editor de vídeo: cortar o fim, anotar uma seta, acelerar um trecho e exportar.
# Antes de gravar a demonstração, faz uma gravação curta para abrir no editor.
lenoshot capture; sleep 1.2
drag 678 148 1137 552 0.1 0.3; sleep 0.4
key v; sleep 1; click_at 1228 586 0.1; sleep 1
glide 1040 260 0.6; lenoshot record-zoom; sleep 0.5; glide 860 330 1.5; lenoshot record-zoom; sleep 0.5
lenoshot record-draw; sleep 0.3; drag 760 330 1010 250 0.3 0.8; lenoshot record-draw; sleep 3
lenoshot record-stop; sleep 4.5
glide 640 400 0.1

rec_start video-editor
sleep 0.8
drag 1165 653 1090 653 0.6 0.8; sleep 0.6                            # corta o fim
click_at 345 653 0.6; sleep 0.4                                      # volta ao início
for _ in 1 2 3 4 5; do click_at 910 82 0.15; done; sleep 0.4         # seta fica 8 s na tela
glide 700 350 0.5; key a; sleep 0.3
drag 480 235 620 330 0.3 0.7; sleep 0.8                              # seta
click_at 153 649 0.6; sleep 0.4                                      # selecionar trecho
drag 520 653 720 653 0.5 0.8; sleep 0.8
click_at 612 661 0.5; sleep 0.6; click_at 573 597 0.4; sleep 1.0     # velocidade 2×
glide 640 420 0.4; key space; sleep 4; key space; sleep 0.6          # reproduz
click_at 1112 755 0.7; sleep 5                                       # exportar
rec_stop
to_gif "$DEMO_REC" "$IMAGES/video-editor.gif" 0.6
# MP4 fora do repositório: para usar, arraste-o numa issue/PR do GitHub e cole o link gerado.
to_mp4 "$DEMO_REC" "$DEMO_WORK/video-editor.mp4" 0.6
