"""Gera a cena de fundo das demonstrações: uma área de trabalho fictícia com um painel de vendas.

Tudo é inventado (nenhum dado real). As posições dos elementos são usadas pelos scripts de
demonstração, então mudar o layout aqui exige ajustar as coordenadas em demo.sh.

Uso: python3 scene.py saida.png [largura altura]
"""
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter, ImageFont

FONT_DIRS = [
    Path("/usr/share/fonts/truetype/inter-zorin-os"),
    Path("/usr/share/fonts/truetype/inter"),
    Path("/usr/share/fonts/opentype/inter"),
]


def font(weight: str, size: int) -> ImageFont.FreeTypeFont:
    for d in FONT_DIRS:
        for name in (f"Inter-{weight}.ttf", f"Inter-{weight}.otf"):
            if (d / name).exists():
                return ImageFont.truetype(str(d / name), size)
    return ImageFont.truetype("DejaVuSans.ttf", size)


def main() -> None:
    out = sys.argv[1]
    w = int(sys.argv[2]) if len(sys.argv) > 2 else 1280
    h = int(sys.argv[3]) if len(sys.argv) > 3 else 800

    # Papel de parede: gradiente diagonal azul-violeta.
    img = Image.new("RGB", (w, h))
    px = img.load()
    for y in range(h):
        for x in range(w):
            t = (x / w * 0.6 + y / h * 0.4)
            px[x, y] = (int(40 + 70 * t), int(52 + 30 * t), int(110 + 80 * t))

    # Janela com sombra.
    win = (110, 70, w - 110, h - 70)
    shadow = Image.new("L", (w, h), 0)
    ImageDraw.Draw(shadow).rounded_rectangle((win[0], win[1] + 14, win[2], win[3] + 14), 16, fill=150)
    shadow = shadow.filter(ImageFilter.GaussianBlur(22))
    img.paste((10, 12, 30), mask=shadow)
    d = ImageDraw.Draw(img)
    d.rounded_rectangle(win, 14, fill=(250, 250, 252))
    # Barra de título.
    d.rounded_rectangle((win[0], win[1], win[2], win[1] + 44), 14, fill=(236, 237, 242))
    d.rectangle((win[0], win[1] + 30, win[2], win[1] + 44), fill=(236, 237, 242))
    for i, c in enumerate([(255, 95, 87), (254, 188, 46), (40, 200, 64)]):
        d.ellipse((win[0] + 18 + i * 22, win[1] + 16, win[0] + 30 + i * 22, win[1] + 28), fill=c)
    d.text(((win[0] + win[2]) / 2, win[1] + 22), "Painel de vendas — Loja Aurora", fill=(70, 72, 85),
           font=font("Medium", 15), anchor="mm")

    x0, y0 = win[0] + 40, win[1] + 76
    d.text((x0, y0), "Resumo do trimestre", fill=(25, 27, 38), font=font("Bold", 30))

    # Bloco de texto (alvo do OCR): x 150–620, y 196–360.
    body = font("Regular", 18)
    lines = [
        "Pedido nº 48213 enviado em 14/11/2026.",
        "Cliente: Mariana Costa — Curitiba, PR",
        "Total: R$ 1.249,90 (3 itens)",
        "Código de rastreio: BR 7731 0482 5519",
        "Previsão de entrega: 5 dias úteis.",
    ]
    for i, line in enumerate(lines):
        d.text((x0, y0 + 60 + i * 32), line, fill=(45, 48, 62), font=body)

    # Paleta (alvo do conta-gotas): quadrados de 64 px a partir de x 150, y 400.
    d.text((x0, y0 + 245), "Paleta da marca", fill=(25, 27, 38), font=font("SemiBold", 18))
    palette = [(255, 107, 107), (255, 179, 71), (72, 199, 142), (64, 156, 255), (155, 89, 255)]
    for i, c in enumerate(palette):
        sx = x0 + i * 84
        d.rounded_rectangle((sx, y0 + 280, sx + 64, y0 + 344), 12, fill=c)
        d.text((sx + 32, y0 + 360), "#%02X%02X%02X" % c, fill=(90, 92, 105), font=font("Medium", 12),
               anchor="mm")

    # Gráfico de barras à direita.
    cx, cy, cw, ch = win[2] - 470, y0 + 60, 420, 300
    d.rounded_rectangle((cx - 20, cy - 50, cx + cw + 10, cy + ch + 40), 12, fill=(242, 243, 248))
    d.text((cx, cy - 36), "Vendas por mês (mil R$)", fill=(25, 27, 38), font=font("SemiBold", 16))
    values = [42, 58, 51, 73, 66, 88]
    months = ["Jun", "Jul", "Ago", "Set", "Out", "Nov"]
    bw = cw / len(values)
    for i, (v, m) in enumerate(zip(values, months)):
        bx = cx + i * bw + 12
        top = cy + ch - v / 100 * ch
        d.rounded_rectangle((bx, top, bx + bw - 24, cy + ch), 6, fill=(64, 156, 255) if i < 5 else (155, 89, 255))
        d.text((bx + (bw - 24) / 2, top - 14), str(v), fill=(70, 72, 85), font=font("Medium", 13), anchor="mm")
        d.text((bx + (bw - 24) / 2, cy + ch + 18), m, fill=(110, 112, 125), font=font("Regular", 13),
               anchor="mm")

    # Rodapé com cartões.
    fy = win[3] - 120
    for i, (label, value) in enumerate([("Pedidos", "1.284"), ("Ticket médio", "R$ 312"), ("Clientes novos", "+18%")]):
        bx = x0 + i * 330
        d.rounded_rectangle((bx, fy, bx + 300, fy + 80), 12, fill=(242, 243, 248))
        d.text((bx + 20, fy + 16), label, fill=(110, 112, 125), font=font("Medium", 14))
        d.text((bx + 20, fy + 38), value, fill=(25, 27, 38), font=font("Bold", 26))

    img.save(out)


if __name__ == "__main__":
    main()
