"""Cópia dos bancos do FMOD para som/ do pacote, sem bpy.

Os arquivos de GUIDs (GUIDs.txt do FMOD Studio, <banco>.bank.guids dos mods da SCS) dão nome aos eventos quando o
Master.strings.bank não vem junto; o Extra os lê de som/.
"""
import os
import shutil


def _de_guids(nome: str) -> bool:
    return nome.lower().endswith(".guids") or nome.lower() == "guids.txt"


def copiar_som(origem: str, pasta: str, com_guids: bool = True) -> tuple[int, list[str]]:
    """Troca os .bank (e os arquivos de GUIDs, se pedido) de som/ pelos da origem. Devolve quantos copiou e os avisos."""
    if not origem or not os.path.isdir(origem):
        return 0, []
    nomes = sorted(os.listdir(origem))
    bancos = [n for n in nomes if n.lower().endswith(".bank")]
    if not bancos:
        return 0, [f"Nenhum .bank em {origem}."]
    guids = [n for n in nomes if _de_guids(n)] if com_guids else []

    destino = os.path.join(pasta, "som")
    os.makedirs(destino, exist_ok=True)
    for antigo in os.listdir(destino):
        if antigo.lower().endswith(".bank") or _de_guids(antigo):
            os.remove(os.path.join(destino, antigo))
    for nome in bancos + guids:
        shutil.copyfile(os.path.join(origem, nome), os.path.join(destino, nome))

    minusculos = {n.lower() for n in bancos}
    avisos = []
    if "master.bank" not in minusculos:
        avisos.append("Falta o Master.bank: sem ele nenhum evento toca. Use o do mesmo projeto do FMOD Studio "
                      "(nos sons da SCS, o do projeto modelo deles).")
    if "master.strings.bank" not in minusculos and not guids:
        avisos.append("Sem Master.strings.bank nem arquivo de GUIDs, o Extra não sabe o nome dos eventos e não liga "
                      "nenhum sozinho.")
    return len(bancos) + len(guids), avisos

