# Extrair texto (OCR) e limpar o resultado.
rec_start ocr
glide 140 200 0.4
lenoshot capture; sleep 1.2
drag 138 198 525 368 0.3 0.9; sleep 0.5
key x; sleep 3.5                                                     # Extrair texto
click_at 526 553 0.6; sleep 1.2                                      # Uma linha
click_at 619 553 0.5; sleep 1.0                                      # Original
click_at 422 553 0.5; sleep 1.2                                      # Só números
click_at 619 553 0.5; sleep 0.8
click_at 847 595 0.6; sleep 2                                        # Copiar texto
rec_stop
to_gif "$DEMO_REC" "$IMAGES/ocr.gif" 0.6
