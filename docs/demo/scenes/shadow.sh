# Sombra e cantos arredondados na captura.
rec_start shadow
glide 150 150 0.4
lenoshot capture; sleep 1.2
drag 130 135 650 525 0.3 0.9; sleep 0.5
click_at 725 553 0.7; sleep 0.8                                      # Sombra e cantos
click_at 694 351 0.5; sleep 1.0                                      # liga a sombra
drag 699 418 780 418 0.4 0.8; sleep 0.6                              # cantos
drag 742 495 805 495 0.4 0.7; sleep 1.0                              # intensidade
click_at 400 650 0.5; sleep 0.5                                      # fecha o painel
click_at 833 553 0.6; sleep 2                                        # copiar
rec_stop
to_gif "$DEMO_REC" "$IMAGES/shadow.gif" 0.6
