"""Gera os modelos .3ds das peças e das ferramentas do mecânico e a textura que eles dividem.

Uso: python build_parts.py <pasta de saída> [pasta para .obj de conferência]

Eixos do arquivo: x para o lado, y para fora do ônibus, z para cima, em metros, com a origem no centro da peça.
Nas ferramentas a origem é o ponto que trabalha: o centro do mostrador, a ponta do soquete, o bico do galão. Quem olha para
a face de fora vê x crescer para a esquerda.
O leitor .3ds do jogo ignora a cor do material e recalcula as normais: a cor vem da textura, e as quinas vivas são
vértices repetidos.
"""
import math
import os
import struct
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

TEXTURE = "pbsl_parts.png"
TILES = ("iron", "aluminium", "steel", "rubber", "fins", "tank", "grille", "plastic", "brass", "red", "bolts", "label",
         "dial", "yellow", "orange", "jug")
COLUMNS, TILE = 4, 256
# Iguais a ToolMotion: varredura do ponteiro e lugar da marca de normal.
NEEDLE_SWEEP, NORMAL_ON_DIAL = 240, 0.6
DIAL_FRONT = 0.03


class Part:
    def __init__(self):
        self.vertices, self.uvs, self.faces = [], [], []

    def quad(self, corners, tile, repeat=(1, 1)):
        """Face de quatro cantos, em sentido anti-horário vista de fora. repeat divide a face para repetir a textura."""
        a, b, c, d = (np.array(p, float) for p in corners)
        columns, rows = repeat
        for i in range(columns):
            for j in range(rows):
                u0, u1, v0, v1 = i / columns, (i + 1) / columns, j / rows, (j + 1) / rows
                points = [a + (b - a) * u + (d - a) * v + (a - b + c - d) * u * v for u, v in ((u0, v0), (u1, v0), (u1, v1), (u0, v1))]
                self._add(points, [(0, 0), (1, 0), (1, 1), (0, 1)], [(0, 1, 2), (0, 2, 3)], tile)

    def box(self, center, size, tile, front=None, repeat=(1, 1)):
        """front troca a textura da face virada para fora (+y)."""
        (cx, cy, cz), (sx, sy, sz) = center, (s / 2 for s in size)
        x0, x1, y0, y1, z0, z1 = cx - sx, cx + sx, cy - sy, cy + sy, cz - sz, cz + sz
        self.quad([(x1, y1, z0), (x0, y1, z0), (x0, y1, z1), (x1, y1, z1)], front or tile, repeat)
        self.quad([(x0, y0, z0), (x1, y0, z0), (x1, y0, z1), (x0, y0, z1)], front or tile, repeat)
        self.quad([(x1, y0, z0), (x1, y1, z0), (x1, y1, z1), (x1, y0, z1)], tile)
        self.quad([(x0, y1, z0), (x0, y0, z0), (x0, y0, z1), (x0, y1, z1)], tile)
        self.quad([(x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)], tile)
        self.quad([(x0, y1, z0), (x1, y1, z0), (x1, y0, z0), (x0, y0, z0)], tile)

    def tube(self, start, end, radius, tile, end_radius=None, cap=None, sides=20):
        """Cilindro ou cone de start a end, com as duas tampas."""
        start, end = np.array(start, float), np.array(end, float)
        end_radius = radius if end_radius is None else end_radius
        axis = (end - start) / np.linalg.norm(end - start)
        side = np.cross(axis, (0, 0, 1) if abs(axis[2]) < 0.9 else (1, 0, 0))
        side /= np.linalg.norm(side)
        other = np.cross(axis, side)
        ring = [side * math.cos(t) + other * math.sin(t) for t in np.linspace(0, 2 * math.pi, sides + 1)]
        points = [start + r * radius for r in ring] + [end + r * end_radius for r in ring]
        uvs = [(i / sides, 0) for i in range(sides + 1)] + [(i / sides, 1) for i in range(sides + 1)]
        n = sides + 1
        self._add(points, uvs, [f for i in range(sides) for f in ((i, i + 1, n + i + 1), (i, n + i + 1, n + i))], tile)
        for center, r, order in ((start, radius, -1), (end, end_radius, 1)):
            disc = [center] + [center + p * r for p in ring]
            flat = [(0.5, 0.5)] + [(0.5 + math.cos(t) / 2, 0.5 + math.sin(t) / 2) for t in np.linspace(0, 2 * math.pi, sides + 1)]
            self._add(disc, flat, [(0, i, i + 1)[::1] if order > 0 else (0, i + 1, i) for i in range(1, sides + 1)], cap or tile)

    def dial(self, radius):
        """Mostrador redondo de ponteiro, virado para fora, com a escala de pé para quem olha."""
        self.tube((0, 0, 0), (0, DIAL_FRONT, 0), radius + 0.008, "steel", sides=32)
        turns = [2 * math.pi * i / 32 for i in range(33)]
        points = [(0, DIAL_FRONT + 0.001, 0)] + [(radius * math.sin(t), DIAL_FRONT + 0.001, radius * math.cos(t)) for t in turns]
        uvs = [(0.5, 0.5)] + [(0.5 - math.sin(t) / 2, 0.5 + math.cos(t) / 2) for t in turns]
        self._add(points, uvs, [(0, i, i + 1) for i in range(1, 33)], "dial")

    def hose(self, points, radius, tile="rubber"):
        for a, b in zip(points, points[1:]):
            self.tube(a, b, radius, tile, sides=12)

    def _add(self, points, uvs, faces, tile):
        base, index = len(self.vertices), TILES.index(tile)
        column, row = index % COLUMNS, index // COLUMNS
        rows = math.ceil(len(TILES) / COLUMNS)
        margin = 0.02
        for p, (u, v) in zip(points, uvs):
            self.vertices.append(tuple(float(c) for c in p))
            self.uvs.append(((column + margin + u * (1 - 2 * margin)) / COLUMNS, 1 - (row + 1 - margin - v * (1 - 2 * margin)) / rows))
        self.faces += [tuple(base + i for i in f) for f in faces]


def radiator():
    p = Part()
    p.box((0, 0, 0), (0.48, 0.06, 0.44), "aluminium", front="fins", repeat=(2, 2))
    for x in (-0.265, 0.265):
        p.box((x, 0, 0), (0.05, 0.09, 0.48), "plastic")
    for z in (-0.235, 0.235):
        p.box((0, 0, z), (0.5, 0.08, 0.03), "aluminium")
    p.tube((0.265, 0, 0.24), (0.265, 0, 0.285), 0.028, "brass")
    p.hose([(0.265, 0.03, 0.17), (0.265, 0.1, 0.17), (0.2, 0.13, 0.21)], 0.024)
    p.hose([(-0.265, 0.03, -0.17), (-0.265, 0.1, -0.17), (-0.2, 0.13, -0.21)], 0.024)
    return p


def engine():
    p = Part()
    p.box((0, 0, -0.03), (0.5, 0.24, 0.26), "iron")
    p.box((0, 0, 0.13), (0.48, 0.2, 0.07), "aluminium", front="bolts")
    p.box((0, 0, 0.2), (0.42, 0.14, 0.07), "red", front="label")
    p.box((0, 0, -0.22), (0.44, 0.18, 0.13), "steel")
    for i in range(6):
        x = -0.19 + i * 0.076
        p.tube((x, 0.09, 0.12), (x, 0.17, 0.1), 0.02, "iron", sides=12)
    p.tube((-0.22, 0.17, 0.1), (0.22, 0.17, 0.1), 0.028, "iron")
    p.tube((0.25, 0, -0.1), (0.3, 0, -0.1), 0.09, "steel", cap="bolts")
    p.tube((0.25, 0.04, 0.09), (0.3, 0.04, 0.09), 0.05, "steel")
    p.tube((-0.14, 0.12, -0.08), (-0.14, 0.21, -0.08), 0.045, "tank")
    p.tube((0.05, 0.12, -0.1), (0.05, 0.18, -0.1), 0.06, "aluminium", cap="grille")
    return p


def gearbox():
    p = Part()
    p.tube((-0.29, 0, 0.02), (-0.24, 0, 0.02), 0.2, "aluminium", cap="bolts", sides=28)
    p.tube((-0.24, 0, 0.02), (-0.08, 0, 0), 0.19, "aluminium", end_radius=0.13, sides=28)
    p.box((0.05, 0, 0), (0.28, 0.24, 0.27), "aluminium", front="bolts")
    for x in (-0.03, 0.05, 0.13):
        p.box((x, 0, 0), (0.018, 0.265, 0.3), "steel")
    p.box((0.04, 0, 0.165), (0.2, 0.14, 0.05), "iron")
    p.tube((0.04, 0, 0.18), (0.04, 0, 0.24), 0.02, "steel", sides=12)
    p.tube((0.19, 0, 0), (0.25, 0, 0), 0.09, "aluminium", end_radius=0.06)
    p.tube((0.25, 0, 0), (0.29, 0, 0), 0.075, "steel", cap="bolts")
    return p


def air_tank():
    p = Part()
    p.tube((-0.34, 0, 0), (0.34, 0, 0), 0.13, "tank", sides=28)
    for s in (-1, 1):
        p.tube((s * 0.34, 0, 0), (s * 0.39, 0, 0), 0.13, "tank", end_radius=0.07, sides=28)
        p.tube((s * 0.18 - 0.015, 0, 0), (s * 0.18 + 0.015, 0, 0), 0.136, "steel", sides=28)
        p.box((s * 0.18, 0, 0.145), (0.05, 0.12, 0.03), "steel")
    p.tube((0.39, 0, 0), (0.43, 0, 0), 0.02, "brass", sides=12)
    p.tube((0, 0, -0.12), (0, 0, -0.155), 0.018, "brass", sides=12)
    p.hose([(-0.39, 0, 0), (-0.44, 0.02, 0.01), (-0.46, 0.06, 0.05)], 0.012)
    return p


def door_cylinder():
    p = Part()
    p.tube((-0.27, 0, 0), (0.09, 0, 0), 0.036, "aluminium", sides=24)
    for x in (-0.27, 0.07):
        p.box((x, 0, 0), (0.035, 0.09, 0.09), "steel", front="bolts")
        p.tube((x, 0, 0.045), (x, 0, 0.07), 0.012, "brass", sides=12)
    p.tube((0.09, 0, 0), (0.3, 0, 0), 0.012, "steel", sides=16)
    p.box((0.32, 0, 0), (0.05, 0.04, 0.045), "iron")
    p.tube((0.325, -0.03, 0), (0.325, 0.03, 0), 0.014, "steel", sides=12)
    p.box((-0.31, 0, 0), (0.05, 0.03, 0.04), "iron")
    p.hose([(-0.27, 0, 0.07), (-0.23, 0, 0.1), (0.03, 0, 0.1), (0.07, 0, 0.07)], 0.007)
    return p


def air_conditioner():
    p = Part()
    p.box((0, 0, 0), (0.76, 0.16, 0.9), "plastic")
    for x in (-0.19, 0.19):
        p.box((x, 0.085, 0.13), (0.32, 0.02, 0.5), "plastic", front="grille", repeat=(2, 3))
    for x in (-0.2, 0.2):
        p.tube((x, 0.08, -0.28), (x, 0.1, -0.28), 0.12, "rubber", cap="grille", sides=28)
    p.tube((0.38, 0, 0.3), (0.43, 0, 0.3), 0.018, "brass", sides=12)
    p.tube((0.38, 0, 0.22), (0.43, 0, 0.22), 0.012, "brass", sides=12)
    return p


def pressure_gauge():
    p = Part()
    p.dial(0.09)
    p.tube((0, 0.012, -0.09), (0, 0.012, -0.13), 0.014, "brass", sides=12)
    p.hose([(0, 0.012, -0.13), (0.012, 0.012, -0.18), (0.004, 0, -0.24), (0, -0.05, -0.29)], 0.009)
    return p


def multimeter():
    p = Part()
    p.box((0, -0.005, -0.07), (0.23, 0.05, 0.38), "yellow")
    p.box((0, -0.004, -0.07), (0.205, 0.054, 0.355), "plastic")
    p.dial(0.09)
    p.tube((0, 0.02, -0.17), (0, 0.035, -0.17), 0.034, "rubber")
    p.box((0, 0.038, -0.158), (0.008, 0.006, 0.026), "yellow")
    for x, color in ((-0.07, "red"), (0.07, "rubber")):
        p.tube((x, 0.02, -0.23), (x, 0.035, -0.23), 0.01, "brass", sides=12)
        p.hose([(x, 0.03, -0.23), (x, 0.05, -0.27), (x * 0.7, 0.03, -0.34), (x * 0.5, -0.04, -0.4)], 0.005, color)
    return p


def caliper():
    p = Part()
    p.dial(0.09)
    p.box((-0.03, 0, -0.085), (0.5, 0.012, 0.03), "steel")
    p.box((0.2, 0, -0.14), (0.028, 0.014, 0.13), "steel")
    p.box((0.075, 0, -0.14), (0.028, 0.014, 0.13), "steel")
    p.box((0.03, 0.004, -0.085), (0.13, 0.022, 0.05), "aluminium")
    p.tube((0, 0.004, -0.108), (0, 0.004, -0.125), 0.012, "steel", sides=12)
    return p


def needle():
    p = Part()
    p.box((0, DIAL_FRONT + 0.005, 0.025), (0.007, 0.003, 0.09), "red")
    p.tube((0, DIAL_FRONT, 0), (0, DIAL_FRONT + 0.009, 0), 0.01, "rubber", sides=16)
    return p


def impact_wrench():
    p = Part()
    p.tube((0, -0.02, 0), (0, 0.045, 0), 0.022, "steel", sides=16)
    p.tube((0, 0.045, 0), (0, 0.075, 0), 0.014, "steel", sides=12)
    p.tube((0, 0.07, 0), (0, 0.11, 0), 0.03, "iron", end_radius=0.046)
    p.tube((0, 0.11, 0), (0, 0.24, 0), 0.046, "orange", cap="bolts", sides=24)
    p.box((0, 0.185, -0.105), (0.036, 0.05, 0.15), "rubber")
    p.box((0, 0.152, -0.06), (0.016, 0.02, 0.03), "red")
    p.box((0, 0.185, -0.19), (0.05, 0.062, 0.022), "iron")
    p.tube((0, 0.185, -0.2), (0, 0.185, -0.23), 0.012, "brass", sides=12)
    p.hose([(0, 0.185, -0.23), (0.01, 0.2, -0.32), (0.05, 0.2, -0.42), (0.13, 0.16, -0.5)], 0.01)
    return p


def ratchet():
    p = Part()
    p.tube((0, -0.01, 0), (0, 0.04, 0), 0.018, "steel", sides=16)
    p.tube((0, 0.036, 0), (0, 0.066, 0), 0.032, "steel", sides=24)
    p.tube((0, 0.051, -0.028), (0, 0.051, -0.17), 0.01, "steel", sides=12)
    p.tube((0, 0.051, -0.15), (0, 0.051, -0.29), 0.016, "red", sides=16)
    p.tube((0, 0.051, -0.29), (0, 0.051, -0.3), 0.017, "rubber", sides=16)
    return p


def jug():
    p = Part()
    p.box((0.2, 0, -0.13), (0.2, 0.13, 0.26), "jug")
    p.box((0.2, 0, 0.008), (0.15, 0.09, 0.016), "jug")
    p.tube((0.13, 0, 0), (0.06, 0, 0.012), 0.024, "jug", sides=16)
    p.tube((0.06, 0, 0.012), (0, 0, 0), 0.018, "rubber", end_radius=0.013, sides=16)
    for x in (0.16, 0.26):
        p.box((x, 0, 0.035), (0.022, 0.026, 0.05), "jug")
    p.box((0.21, 0, 0.066), (0.122, 0.026, 0.02), "jug")
    return p


def bucket():
    p = Part()
    p.tube((0, 0, 0), (0, 0, 0.24), 0.11, "yellow", end_radius=0.15, cap="tank", sides=28)
    p.tube((0, 0, 0.225), (0, 0, 0.243), 0.156, "iron", cap="tank", sides=28)
    handle = [(0.155 * math.cos(t), 0.155 * math.sin(t) * 0.8, 0.235 - 0.02 * math.sin(t)) for t in np.linspace(0, math.pi, 9)]
    p.hose(handle, 0.005, "steel")
    return p


TOOLS = {"pressure_gauge": pressure_gauge, "multimeter": multimeter, "caliper": caliper, "needle": needle, "impact_wrench": impact_wrench, "ratchet": ratchet,
         "jug": jug, "bucket": bucket}
PARTS = {"radiator": radiator, "engine": engine, "gearbox": gearbox, "air_tank": air_tank, "door_cylinder": door_cylinder, "air_conditioner": air_conditioner}


def draw_dial(draw):
    middle, dark = TILE / 2, (28, 29, 32)

    def tick(fraction, inner, width, color=dark):
        turn = math.radians((fraction - 0.5) * NEEDLE_SWEEP)
        draw.line([(middle + r * math.sin(turn), middle - r * math.cos(turn)) for r in (inner, 116)], fill=color, width=width)

    for i in range(41):
        tick(i / 40, 90 if i % 4 == 0 else 103, 6 if i % 4 == 0 else 3)
    tick(NORMAL_ON_DIAL, 76, 13, (24, 128, 62))


def texture():
    rows = math.ceil(len(TILES) / COLUMNS)
    sheet = Image.new("RGB", (COLUMNS * TILE, rows * TILE))
    random = np.random.default_rng(7)
    colors = {"iron": (72, 74, 78), "aluminium": (168, 172, 176), "steel": (128, 132, 138), "rubber": (30, 30, 32), "fins": (120, 124, 128), "tank": (38, 60, 96),
              "grille": (58, 60, 63), "plastic": (196, 197, 192), "brass": (176, 138, 66), "red": (150, 34, 28), "bolts": (150, 154, 158), "label": (150, 34, 28),
              "dial": (238, 238, 232), "yellow": (222, 170, 28), "orange": (206, 92, 24), "jug": (56, 104, 168)}
    for index, name in enumerate(TILES):
        noise = Image.fromarray((random.normal(0, 1, (TILE, TILE)) * 12 + 128).clip(0, 255).astype("uint8")).filter(ImageFilter.GaussianBlur(1.2))
        grain = (np.asarray(noise, float) - 128)[..., None]
        tile = Image.fromarray((np.array(colors[name], float) + grain * (2.2 if name in ("iron", "aluminium") else 1)).clip(0, 255).astype("uint8"))
        draw = ImageDraw.Draw(tile)
        if name == "fins":
            for y in range(0, TILE, 8):
                draw.line((0, y, TILE, y), fill=(62, 65, 69), width=4)
            for x in range(0, TILE, 32):
                draw.rectangle((x, 0, x + 6, TILE), fill=(150, 154, 158))
        elif name == "grille":
            for y in range(6, TILE, 22):
                draw.rectangle((10, y, TILE - 10, y + 11), fill=(20, 21, 23))
                draw.line((10, y + 12, TILE - 10, y + 12), fill=(120, 122, 126), width=2)
        elif name == "bolts":
            for x in (28, TILE // 2, TILE - 28):
                for y in (28, TILE // 2, TILE - 28):
                    if (x, y) == (TILE // 2, TILE // 2):
                        continue
                    draw.ellipse((x - 14, y - 14, x + 14, y + 14), fill=(96, 99, 104))
                    draw.regular_polygon((x, y, 10), 6, fill=(188, 191, 195))
        elif name == "label":
            draw.rectangle((40, 84, TILE - 40, 172), outline=(214, 208, 196), width=5)
            for y in (108, 128, 148):
                draw.line((62, y, TILE - 62, y), fill=(214, 208, 196), width=6)
        elif name == "dial":
            draw_dial(draw)
            sheet.paste(tile, (index % COLUMNS * TILE, index // COLUMNS * TILE))
            continue
        edge = Image.new("L", (TILE, TILE), 150)
        ImageDraw.Draw(edge).rectangle((9, 9, TILE - 10, TILE - 10), fill=255)
        shade = np.asarray(edge.filter(ImageFilter.GaussianBlur(7)), float)[..., None] / 255
        tile = Image.fromarray((np.asarray(tile, float) * shade).clip(0, 255).astype("uint8"))
        sheet.paste(tile, (index % COLUMNS * TILE, index // COLUMNS * TILE))
    return sheet


def chunk(kind, *content):
    body = b"".join(content)
    return struct.pack("<HI", kind, len(body) + 6) + body


def text(value):
    return value.encode("ascii") + b"\0"


def to_3ds(name, part):
    count = len(part.vertices)
    assert count < 65536, name
    vertices = struct.pack("<H", count) + b"".join(struct.pack("<3f", *v) for v in part.vertices)
    uvs = struct.pack("<H", count) + b"".join(struct.pack("<2f", *uv) for uv in part.uvs)
    faces = struct.pack("<H", len(part.faces)) + b"".join(struct.pack("<4H", *f, 7) for f in part.faces)
    using = text("parts") + struct.pack("<H", len(part.faces)) + b"".join(struct.pack("<H", i) for i in range(len(part.faces)))
    material = chunk(0xAFFF, chunk(0xA000, text("parts")), chunk(0xA200, chunk(0xA300, text(TEXTURE))))
    mesh = chunk(0x4100, chunk(0x4110, vertices), chunk(0x4140, uvs), chunk(0x4120, faces, chunk(0x4130, using)))
    return chunk(0x4D4D, chunk(0x0002, struct.pack("<I", 3)), chunk(0x3D3D, chunk(0x3D3E, struct.pack("<I", 3)), material, chunk(0x4000, text(name), mesh)))


def to_obj(part):
    lines = ["mtllib parts.mtl", "usemtl parts"] + ["v %f %f %f" % v for v in part.vertices] + ["vt %f %f" % uv for uv in part.uvs]
    return "\n".join(lines + ["f " + " ".join(f"{i + 1}/{i + 1}" for i in f) for f in part.faces]) + "\n"


def main():
    output = sys.argv[1]
    os.makedirs(output, exist_ok=True)
    texture().save(os.path.join(output, TEXTURE), optimize=True)
    for name, build in {**PARTS, **TOOLS}.items():
        part = build()
        with open(os.path.join(output, name + ".3ds"), "wb") as file:
            file.write(to_3ds(name, part))
        size = np.ptp(np.array(part.vertices), axis=0)
        print(f"{name}: {len(part.vertices)} vértices, {len(part.faces)} triângulos, {size.round(2)} m")
        if len(sys.argv) > 2:
            os.makedirs(sys.argv[2], exist_ok=True)
            with open(os.path.join(sys.argv[2], name + ".obj"), "w") as file:
                file.write(to_obj(part))


if __name__ == "__main__":
    main()
