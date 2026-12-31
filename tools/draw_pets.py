from pathlib import Path
from argparse import ArgumentParser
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
    # Keep the supplied expression and transparent edges in every pose.
    with Image.open(OUT / 'source' / 'klee.png') as original:
        picture = original.convert('RGBA')
    picture = picture.crop(picture.getbbox())
    picture.thumbnail((266, 266), Image.Resampling.LANCZOS)
    if action == 'blink':
        picture = picture.resize((picture.width, round(picture.height * .965)), Image.Resampling.LANCZOS)
    elif action in ('wave', 'pet', 'feed'):
        angle = {'wave': -5, 'pet': 3, 'feed': -2}[action]
        picture = picture.rotate(angle, Image.Resampling.BICUBIC, expand=True)

    frame = Image.new('RGBA', (320, 320))
    bottom = picture.getbbox()[3]
    frame.alpha_composite(picture, ((frame.width - picture.width) // 2, 304 - bottom))
    draw = ImageDraw.Draw(frame)
    if action == 'pet':
        draw.ellipse((261, 31, 275, 45), fill='#F4989F')
        draw.ellipse((272, 31, 286, 45), fill='#F4989F')
        draw.polygon([(261, 39), (286, 39), (274, 54)], fill='#F4989F')
    elif action in ('wave', 'feed'):
        x, y = (276, 38) if action == 'wave' else (279, 224)
        draw.polygon([(x, y - 10), (x + 3, y - 3), (x + 10, y), (x + 3, y + 3),
                      (x, y + 10), (x - 3, y + 3), (x - 10, y), (x - 3, y - 3)], fill='#F6CC77')
    return frame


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


def niuniu(action):
    with Image.open(OUT / 'source' / 'niuniu.png') as original:
        picture = original.convert('RGBA')
    picture.thumbnail((408, 420), Image.Resampling.LANCZOS)
    if action == 'blink':
        picture = picture.resize((picture.width, round(picture.height * .97)), Image.Resampling.LANCZOS)
    elif action in ('wave', 'pet', 'feed'):
        picture = picture.rotate({'wave': -8, 'pet': 4, 'feed': -3}[action],
                                 Image.Resampling.BICUBIC, expand=True)

    frame = Image.new('RGBA', (448, 448))
    frame.alpha_composite(picture, ((frame.width - picture.width) // 2, 428 - picture.getbbox()[3]))
    draw = ImageDraw.Draw(frame)
    if action == 'pet':
        draw.ellipse((338, 93, 357, 112), fill='#F699A3')
        draw.ellipse((352, 93, 371, 112), fill='#F699A3')
        draw.polygon([(338, 103), (371, 103), (354, 124)], fill='#F699A3')
    elif action in ('wave', 'feed'):
        x, y = (350, 90) if action == 'wave' else (350, 252)
        draw.polygon([(x, y - 15), (x + 4, y - 4), (x + 15, y), (x + 4, y + 4),
                      (x, y + 15), (x - 4, y + 4), (x - 15, y), (x - 4, y - 4)], fill='#F5CB72')
    return frame


if __name__ == '__main__':
    parser = ArgumentParser(description='Regenerate desktop pet sprites.')
    parser.add_argument('--pet', choices=('klee', 'melody', 'niuniu'), help='Only rebuild this pet.')
    args = parser.parse_args()
    OUT.mkdir(exist_ok=True)
    for name, draw in [('klee', klee), ('melody', melody), ('niuniu', niuniu)]:
        if args.pet is None or name == args.pet:
            for action in ('idle', 'blink', 'wave', 'pet', 'feed'):
                draw(action).save(OUT / f'{name}-{action}.png')

    if args.pet in (None, 'klee'):
        icon = Image.new('RGBA', (160, 160))
        ImageDraw.Draw(icon).rounded_rectangle((0, 0, 159, 159), radius=37, fill='#fbe5dc')
        icon.alpha_composite(klee('idle').resize((145, 145), Image.Resampling.LANCZOS), (8, 6))
        icon.save(OUT / 'pawroom.ico', sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128)])
