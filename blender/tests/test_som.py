import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "extra_onibus"))
import som  # noqa: E402


def arquivos(pasta, *nomes):
    os.makedirs(pasta, exist_ok=True)
    for nome in nomes:
        with open(os.path.join(pasta, nome), "w") as f:
            f.write(nome)


def test_copies_banks_and_guids_and_replaces_old_ones(tmp_path):
    origem, pacote = str(tmp_path / "build"), str(tmp_path / "pacote")
    arquivos(origem, "master.bank", "motor.bank", "motor.bank.guids", "GUIDs.txt", "leia.txt")
    arquivos(os.path.join(pacote, "som"), "velho.bank", "velho.bank.guids", "outro.txt")

    copiados, avisos = som.copiar_som(origem, pacote)

    assert copiados == 4 and avisos == []
    assert sorted(os.listdir(os.path.join(pacote, "som"))) == ["GUIDs.txt", "master.bank", "motor.bank", "motor.bank.guids", "outro.txt"]


def test_without_guids_checkbox_only_banks_go_and_names_are_missing(tmp_path):
    origem, pacote = str(tmp_path / "build"), str(tmp_path / "pacote")
    arquivos(origem, "master.bank", "motor.bank", "GUIDs.txt")

    copiados, avisos = som.copiar_som(origem, pacote, com_guids=False)

    assert copiados == 2
    assert sorted(os.listdir(os.path.join(pacote, "som"))) == ["master.bank", "motor.bank"]
    assert len(avisos) == 1 and "nome dos eventos" in avisos[0]


def test_missing_master_is_warned(tmp_path):
    origem, pacote = str(tmp_path / "build"), str(tmp_path / "pacote")
    arquivos(origem, "om-924_la.bank", "om-924_la.bank.guids")

    copiados, avisos = som.copiar_som(origem, pacote)

    assert copiados == 2 and len(avisos) == 1 and "Master.bank" in avisos[0]


def test_nothing_to_copy(tmp_path):
    assert som.copiar_som("", str(tmp_path)) == (0, [])
    assert som.copiar_som(str(tmp_path / "nada"), str(tmp_path)) == (0, [])
    arquivos(str(tmp_path / "vazio"), "leia.txt")
    copiados, avisos = som.copiar_som(str(tmp_path / "vazio"), str(tmp_path / "pacote"))
    assert copiados == 0 and "Nenhum .bank" in avisos[0]
    assert not os.path.exists(str(tmp_path / "pacote"))
