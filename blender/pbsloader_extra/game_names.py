import re

KIND_NONE = "NONE"
KIND_WHEEL = "WHEEL"
KIND_STEERING = "STEERING"
KIND_DOOR = "DOOR"
KIND_SPEED_POINTER = "SPEED_POINTER"
KIND_RPM_POINTER = "RPM_POINTER"
KIND_EXCLUDE = "EXCLUDE"

KIND_ITEMS = (
    (KIND_NONE, "Sem marca", "Objeto sem função própria no jogo"),
    (KIND_WHEEL, "Roda", "Roda que gira e esterça"),
    (KIND_STEERING, "Volante", "Volante do motorista"),
    (KIND_DOOR, "Porta", "Folha de uma porta de passageiros"),
    (KIND_SPEED_POINTER, "Ponteiro de velocidade do jogo", "Velocímetro que o jogo gira pelo .ini (não é do rig)"),
    (KIND_RPM_POINTER, "Ponteiro de rpm do jogo", "Conta-giros que o jogo gira pelo .ini (não é do rig)"),
    (KIND_EXCLUDE, "Excluir do GLB", "Não vai para o GLB (sobra, referência, peça de outro jogo)"),
)

# O jogo só liga fl/fr na frente e rl/rr com eixos 2 a 5 atrás; outro nome não vira eixo.
WHEEL_POSITIONS = (
    ("fl", "Dianteira esquerda", ""),
    ("fr", "Dianteira direita", ""),
    ("rl", "Traseira esquerda", "Primeiro eixo traseiro"),
    ("rr", "Traseira direita", "Primeiro eixo traseiro"),
    ("rl2", "Traseira esquerda, eixo 2", ""),
    ("rr2", "Traseira direita, eixo 2", ""),
    ("rl3", "Traseira esquerda, eixo 3", ""),
    ("rr3", "Traseira direita, eixo 3", ""),
    ("rl4", "Traseira esquerda, eixo 4", ""),
    ("rr4", "Traseira direita, eixo 4", ""),
    ("rl5", "Traseira esquerda, eixo 5", ""),
    ("rr5", "Traseira direita, eixo 5", ""),
)

DOOR_SIDES = (
    ("RIGHT", "Direita", "Lado do passageiro"),
    ("LEFT", "Esquerda", "Lado do motorista"),
)

STEERING_NODE = "_steering_wheel_"
SPEED_POINTER_NODE = "_speed_"
RPM_POINTER_NODE = "_rpm_"

WHEEL_RX = re.compile(r"_wheel_(f|r)(l|r)(\d?)_")
DOOR_RX = re.compile(r"_(r|l)door_(\d)x(\d)_")

# O doctor do extra avisa destes trechos porque o jogo os interpreta no nome do nó.
GAME_SUFFIX_RX = re.compile(
    r"_det1|_rand_\d+_|_gps_|_transparent_|_cutout_|_emissive_|_additive_|_invisible_"
    r"|_gencol_|_dirtroad_|_low_speed_zone_|_force_exit_"
)

MAX_DOOR_NUMBER = 6
MAX_DOOR_LEAF = 2


def wheel_node_name(position):
    return f"_wheel_{position}_"


def door_node_name(side, number, leaf):
    return f"_{'r' if side == 'RIGHT' else 'l'}door_{number}x{leaf}_"


def is_game_pointer(name):
    """Nó que o jogo transforma em ponteiro (ele gira uma cópia e deixa o original inativo)."""
    return STEERING_NODE in name or RPM_POINTER_NODE in name or SPEED_POINTER_NODE in name.replace("_low_speed_zone_", "")


def is_exact_game_name(name):
    if name in (STEERING_NODE, SPEED_POINTER_NODE, RPM_POINTER_NODE):
        return True
    wheel = WHEEL_RX.fullmatch(name)
    if wheel:
        return wheel.group(1) + wheel.group(2) + wheel.group(3) in {p for p, _, _ in WHEEL_POSITIONS}
    door = DOOR_RX.fullmatch(name)
    return bool(door) and 1 <= int(door.group(2)) <= MAX_DOOR_NUMBER and int(door.group(3)) <= MAX_DOOR_LEAF


def embedded_game_name(name):
    for rx in (WHEEL_RX, DOOR_RX):
        match = rx.search(name)
        if match:
            return match.group(0)
    if STEERING_NODE in name:
        return STEERING_NODE
    if SPEED_POINTER_NODE in name.replace("_low_speed_zone_", ""):
        return SPEED_POINTER_NODE
    if RPM_POINTER_NODE in name:
        return RPM_POINTER_NODE
    return None
