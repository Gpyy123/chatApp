from pathlib import Path
from math import cos, sin, pi
from PIL import Image, ImageDraw

OUT = Path(__file__).resolve().parents[1] / 'assets'
S = 4
SIZE = 160


class Sprite:
    def __init__(self, ink):
        self.ink = ink
        self.image = Image.new('RGBA', (SIZE * S, SIZE * S))
        self.draw = ImageDraw.Draw(self.image)

    def box(self, box):
        return tuple(round(x * S) for x in box)

    def oval(self, box, fill, outline=False, width=2):
        self.draw.ellipse(self.box(box), fill, self.ink if outline else None, round(width * S))

    def line(self, coords, fill=None, width=2):
        color = fill or self.ink
        self.draw.line([(round(x * S), round(y * S)) for x, y in coords], color, round(width * S), joint='curve')
        r = width / 2
        for x, y in (coords[0], coords[-1]):
            self.oval((x-r, y-r, x+r, y+r), color)

    def poly(self, coords, fill, outline=True, width=2):
        self.draw.polygon([(round(x * S), round(y * S)) for x, y in coords], fill)
        if outline:
            self.line(coords + [coords[0]], width=width)

    def rounded(self, box, fill, radius=8, outline=True):
        self.draw.rounded_rectangle(self.box(box), radius * S, fill, self.ink if outline else None, 2 * S)

    def arc(self, box, start, stop, fill=None, width=2):
        self.draw.arc(self.box(box), start, stop, fill or self.ink, round(width * S))

    def star(self, x, y, size, fill):
        self.poly([(x + cos(-pi / 2 + i*pi/4) * size * (1 if i % 2 == 0 else .27),
                    y + sin(-pi / 2 + i*pi/4) * size * (1 if i % 2 == 0 else .27)) for i in range(8)], fill, False)

    def face(self, eyes, y, action, color):
        for x in eyes:
            if action in ('blink', 'pet'):
                self.arc((x-5, y-2, x+5, y+5), 195, 345, width=2.3)
            else:
                self.oval((x-3.6, y-6, x+3.6, y+6), color)
                self.oval((x-1.9, y-4.6, x+.8, y-1.8), '#fff9ef')
        x = sum(eyes) / 2
        if action == 'feed':
            self.oval((x-4, y+8, x+4, y+16), self.ink)
            self.oval((x-2.4, y+12, x+2.4, y+15), '#ef8992')
        else:
            self.arc((x-4, y+6, x+4, y+12), 22, 158, width=1.5)

    def effects(self, action, color):
        if action == 'wave':
            self.star(134, 70, 7, color)
            self.star(145, 58, 4, color)
        elif action == 'pet':
            self.oval((124, 43, 134, 53), color)
            self.oval((130, 43, 140, 53), color)
            self.poly([(124, 48), (140, 48), (132, 58)], color, False)
        elif action == 'feed':
            self.star(129, 111, 5, color)
            self.star(139, 102, 3, color)

    def finish(self):
        return self.image.resize((SIZE, SIZE), Image.Resampling.LANCZOS)


def klee(action):
    s = Sprite('#673331')
    red, bright, gold, cream = '#bc3745', '#e75b56', '#ffd18a', '#fff2d5'
    skin, hair = '#ffe4ce', '#f8d598'
    s.oval((22, 140, 138, 151), (86, 42, 41, 30))
    s.rounded((89, 93, 121, 133), '#ad694d', 10)
    s.rounded((109, 104, 124, 123), '#d59763', 5)
    s.poly([(53, 44), (37, 54), (34, 75), (44, 102), (60, 111), (63, 59)], hair)
    s.poly([(99, 46), (117, 55), (125, 77), (116, 104), (103, 112), (97, 65)], hair)
    s.rounded((55, 119, 75, 144), '#995745', 6)
    s.rounded((84, 119, 104, 144), '#995745', 6)
    s.rounded((50, 135, 76, 145), '#7e4240', 5)
    s.rounded((84, 135, 109, 145), '#7e4240', 5)
    s.poly([(62, 96), (51, 105), (44, 124), (55, 130), (66, 118), (94, 118), (105, 129),
            (117, 122), (108, 104), (96, 95)], bright)
    s.poly([(62, 99), (55, 119), (53, 133), (69, 137), (91, 137), (106, 133), (99, 112), (94, 99)], red)
    s.line([(57, 129), (70, 132), (90, 132), (102, 129)], cream, 3)
    s.line([(80, 105), (80, 130)], gold, 2)
    s.poly([(62, 98), (78, 104), (69, 114), (61, 109)], cream)
    s.poly([(98, 98), (82, 104), (91, 114), (99, 109)], cream)
    s.oval((76, 103, 84, 112), gold, True)
    s.oval((37, 72, 56, 87), skin, True)
    s.oval((103, 72, 122, 87), skin, True)
    s.oval((43, 43, 117, 105), skin, True, 2.4)
    s.poly([(43, 72), (41, 61), (47, 40), (62, 36), (97, 35), (113, 46), (118, 70),
            (107, 64), (108, 82), (97, 67), (93, 58), (81, 71), (83, 57), (68, 73), (67, 62), (55, 77), (54, 65)], hair)
    s.line([(58, 62), (66, 54)], '#ffe9b9', 2)
    s.oval((52, 87, 64, 92), '#f5a69a')
    s.oval((96, 87, 108, 92), '#f5a69a')
    s.face((66, 94), 82, action, '#a8403c')
    s.poly([(106, 47), (116, 27), (125, 20), (130, 21), (130, 27), (122, 43)], cream)
    s.line([(113, 41), (123, 29)], '#d59866')
    s.oval((34, 15, 118, 61), red, True, 2.5)
    s.arc((40, 19, 110, 55), 197, 318, '#f27e70', 3)
    s.oval((29, 42, 122, 64), bright, True, 2.4)
    s.arc((36, 37, 115, 60), 15, 165, gold, 2)
    for x, y in [(76, 28), (68, 33), (84, 33), (76, 37)]:
        s.oval((x-4, y-4, x+4, y+4), gold)
    s.line([(76, 36), (76, 43), (80, 45)], gold, 1.5)
    if action == 'wave':
        s.line([(105, 119), (118, 107), (122, 93)], width=14)
        s.line([(105, 119), (118, 107), (122, 93)], bright, 10)
        s.oval((117, 86, 128, 99), skin, True)
    elif action == 'feed':
        s.rounded((62, 119, 98, 130), '#fff2d5', 5)
        s.oval((74, 108, 88, 127), '#eb9b66', True)
    s.effects(action, '#ed8058')
    return s.finish()


def melody(action):
    s = Sprite('#753e53')
    pink, light, pale = '#e7689e', '#f996bc', '#fff9f4'
    s.oval((24, 140, 136, 151), (96, 49, 62, 27))
    s.oval((51, 99, 109, 143), pale, True, 2.5)
    s.oval((48, 127, 75, 145), pale, True)
    s.oval((85, 127, 112, 145), pale, True)
    s.oval((36, 106, 62, 124), pale, True)
    if action == 'wave':
        s.oval((104, 85, 129, 108), pale, True)
    else:
        s.oval((98, 107, 123, 125), pale, True)
    s.oval((33, 9, 62, 74), pink, True, 2.5)
    s.oval((40, 16, 49, 54), light)
    s.poly([(89, 57), (97, 35), (113, 24), (129, 22), (138, 30), (138, 38), (128, 49), (116, 51),
            (109, 62)], pink, True, 2.5)
    s.line([(114, 34), (126, 30), (130, 31)], light, 4)
    s.oval((27, 44, 132, 113), pink, True, 2.5)
    s.arc((30, 48, 127, 109), 188, 285, light, 3)
    s.oval((41, 60, 119, 106), pale, True, 1.8)
    s.oval((53, 88, 65, 93), '#f7bfd0')
    s.oval((95, 88, 107, 93), '#f7bfd0')
    s.face((64, 96), 83, action, '#4f3440')
    s.oval((75, 86, 85, 92), '#f7c454')
    if action != 'feed':
        s.oval((75, 92, 85, 98), pale)
    for x, y in [(114, 43), (107, 48), (121, 48), (110, 56), (119, 56)]:
        s.oval((x-5, y-5, x+5, y+5), '#fff2ee', True, 1.2)
    s.oval((110, 47, 118, 55), '#f7c454', True, 1.2)
    if action == 'feed':
        s.oval((66, 111, 95, 134), '#e887a0', True)
        s.line([(74, 114), (79, 110), (86, 113)], '#55917b', 3)
        s.oval((75, 120, 78, 123), '#ffe6c7')
        s.oval((84, 123, 87, 126), '#ffe6c7')
    s.effects(action, '#eb7da5')
    return s.finish()


OUT.mkdir(exist_ok=True)
for name, draw in [('klee', klee), ('melody', melody)]:
    for action in ('idle', 'blink', 'wave', 'pet', 'feed'):
        draw(action).save(OUT / f'{name}-{action}.png')

icon = Image.new('RGBA', (160, 160))
ImageDraw.Draw(icon).rounded_rectangle((0, 0, 159, 159), radius=37, fill='#fbe5dc')
icon.alpha_composite(klee('idle').resize((145, 145), Image.Resampling.LANCZOS), (8, 6))
icon.save(OUT / 'pawroom.ico', sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128)])
