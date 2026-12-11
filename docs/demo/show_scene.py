"""Mostra a cena de fundo numa janela GTK sem borda, cobrindo a tela virtual inteira.

GTK usa o tema de cursor do sistema (setas normais na gravação); o ffplay/SDL mostrava o "X"
padrão do X11. Uso: python3 show_scene.py cena.png
"""
import sys

import gi

gi.require_version("Gtk", "3.0")
gi.require_version("Gdk", "3.0")
from gi.repository import Gdk, Gtk  # noqa: E402

win = Gtk.Window(title="lenoshot-demo-scene")
win.set_decorated(False)
win.set_accept_focus(False)
win.set_type_hint(Gdk.WindowTypeHint.DESKTOP)   # o WM deixa a cena sempre por baixo
win.add(Gtk.Image.new_from_file(sys.argv[1]))
win.move(0, 0)
win.connect("realize", lambda w: w.get_window().set_cursor(
    Gdk.Cursor.new_from_name(w.get_display(), "default")))
win.connect("destroy", Gtk.main_quit)
win.show_all()
Gtk.main()
