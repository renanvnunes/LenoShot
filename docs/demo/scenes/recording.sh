# Gravação da área com zoom (lupa) e desenho ao vivo; ao parar, o editor de vídeo abre.
rec_start recording
glide 690 160 0.4
lenoshot capture; sleep 1.2
drag 678 148 1137 552 0.3 0.9; sleep 0.5
key v; sleep 1.2
click_at 1228 586 0.6; sleep 1.5                                     # Gravar
glide 1040 260 0.8
lenoshot record-zoom; sleep 0.6; glide 900 330 1.2; sleep 0.8; lenoshot record-zoom; sleep 0.6
lenoshot record-draw; sleep 0.4
drag 760 330 1010 250 0.4 0.8; sleep 0.8; lenoshot record-draw; sleep 0.8
lenoshot record-stop; sleep 4.5                                      # abre o editor
rec_stop
to_gif "$DEMO_REC" "$IMAGES/recording.gif" 0.6
