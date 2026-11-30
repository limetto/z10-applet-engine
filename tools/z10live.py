#!/usr/bin/env python3
"""
z10live – Test: lässt sich die Tastenbeleuchtung der EVGA Z10 (Nicht-RGB) live ändern, ohne zu speichern?

Unleash schreibt die Tastenmaske mit „10 P“ und speichert am Ende mit „12 P“ in den Flash. Dieser Test prüft,
ob die Maske schon ohne „12“ wirkt – und ob sie dabei nur im Arbeitsspeicher landet. Dann wären Live-Effekte
möglich (Lauflicht, VU-Meter über die Zahlenreihe, Tasten für ein Spiel hervorheben …).

Ablauf von „test“ (interaktiv, du bestätigst jeden Schritt mit j/n):
  A  nur „10 P <Maske>“ (nur W A S D an)                → wirkt das sofort?
  B  „01 P“ und dann „10 P <Maske>“                     → falls A nichts tut
  C  „10 P <Maske>“ und den unveränderten Block mit „02“ → falls auch B nichts tut (02 schreibt in den Flash,
                                                            aber nur den Block, der sich nicht ändert)
  Wenn eine Variante wirkt:
  -  Lauflicht über die Zahlenreihe, erst 200 ms, dann 100 ms, dann 50 ms pro Bild → wie schnell geht es?
  -  am Ende die ursprüngliche Maske auf dieselbe Weise zurück (ohne Speichern)

Danach „check“: Tastatur ab- und wieder anstecken, dann  python z10live.py check
  → liest die gespeicherte Maske und vergleicht sie mit der vor dem Test. Gleich = die Live-Änderungen landen
    nicht im Flash (gut). Verschieden = sie wurden gespeichert (dann „restore“ ausführen).

Befehle:
  test      der Test oben (Profil muss im Modus „Customize“ = Tastenauswahl sein)
  wasd      nur W A S D live setzen (10 P, ohne Speichern) und beenden – dann OHNE Zurücksetzen ab-/anstecken:
            leuchtet danach wieder die alte Auswahl, landet „10 P“ nicht im Flash
  check     nach dem Ab-/Anstecken: wurde etwas dauerhaft gespeichert?
  restore   ursprüngliche Maske mit der vollen Unleash-Sequenz (inkl. Speichern) zurückschreiben

Vorher EVGA Unleash UND die Z10 Applet Engine beenden. Liegt im selben Ordner wie z10light.py.
Abhängigkeit:  pip install hidapi
"""
import json
import os
import sys
import time

from z10light import KEY_TABLE, Z10Light, key_name, describe_block

STATE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "z10live_state.json")

WASD = [16, 10, 18, 26]                                  # W A S D
NUMBER_ROW = [KEY_TABLE.index(u) for u in range(0x1E, 0x28)]   # 1 2 … 9 0


def mask_of(positions) -> bytes:
    m = bytearray(256)
    for p in positions:
        m[p] = 1
    return bytes(m)


def ask(question: str) -> bool:
    while True:
        a = input(f"{question} [j/n] ").strip().lower()
        if a in ("j", "ja", "y", "yes"):
            return True
        if a in ("n", "nein", "no"):
            return False


def alive(z: Z10Light) -> bool:
    """Antwortet die Tastatur noch? (Nach zu schnellen Befehlen hing die Firmware schon einmal.)"""
    try:
        z.status()
        return True
    except OSError as e:
        print(f"\n!! Die Tastatur antwortet nicht mehr ({e}).")
        print("   Bitte ab- und wieder anstecken. Danach:  python z10live.py check")
        return False


# --- die drei Varianten, eine Maske „live“ zu setzen ------------------------------------------------------------
def send_a(z: Z10Light, profile: int, mask: bytes, block: bytes):
    z.set(0x10, profile, mask)
    time.sleep(0.05)


def send_b(z: Z10Light, profile: int, mask: bytes, block: bytes):
    z.set(0x01, profile)
    time.sleep(0.05)
    z.set(0x10, profile, mask)
    time.sleep(0.05)


def send_c(z: Z10Light, profile: int, mask: bytes, block: bytes):
    z.set(0x10, profile, mask)
    time.sleep(0.05)
    z.set(0x02, profile, block)
    time.sleep(0.05)


VARIANTS = [
    ("A", "nur 10 P", send_a),
    ("B", "01 P, dann 10 P", send_b),
    ("C", "10 P, dann unveränderter Block per 02", send_c),
]


def chase(z: Z10Light, profile: int, block: bytes, send, delay: float, rounds: int = 2) -> bool:
    print(f"   Lauflicht mit {int(delay * 1000)} ms pro Bild …")
    t0 = time.time()
    frames = 0
    for _ in range(rounds):
        for p in NUMBER_ROW:
            start = time.time()
            send(z, profile, mask_of([p]), block)
            frames += 1
            rest = delay - (time.time() - start)
            if rest > 0:
                time.sleep(rest)
    took = time.time() - t0
    print(f"   {frames} Bilder in {took:.1f} s ({frames / took:.1f} Bilder/s)")
    return alive(z)


def test(z: Z10Light):
    st = z.status()
    profile = st[2]
    block = z.read_block(profile)
    mode = block[4] & 0x7F
    print(f"Aktives Profil {profile}: {describe_block(block)}")
    if mode != 1:
        sys.exit("Das Profil ist nicht im Modus „Customize“ (Tastenauswahl). Bitte in der App unter Beleuchtung "
                 "auf Tastenauswahl stellen und speichern, dann den Test erneut starten.")
    if block[5] == 0:
        sys.exit("Die Helligkeit ist 0 – es würde nichts leuchten. Bitte in der App erhöhen.")
    original = z.read_mask(profile)
    on = [i for i in range(128) if original[i]]
    print(f"Maske vorher: {len(on)} Tasten an.")
    if not os.path.exists(STATE):
        with open(STATE, "w") as f:
            json.dump({"profile": profile, "mask": original.hex(), "block": block.hex()}, f, indent=1)
        print(f"Ausgangszustand gesichert: {STATE}")

    worked = None
    for name, desc, send in VARIANTS:
        print(f"\nVariante {name}: {desc} – nur W A S D sollen leuchten.")
        send(z, profile, mask_of(WASD), block)
        time.sleep(1.5)
        if not alive(z):
            return
        if ask("Leuchten jetzt (nur) W, A, S, D?"):
            worked = (name, send)
            break
        # zurück auf die ursprüngliche Maske, bevor die nächste Variante kommt
        send(z, profile, original, block)
        time.sleep(1.0)

    if worked is None:
        print("\nKeine Variante wirkt ohne Speichern. Live-Effekte gehen damit (so) nicht.")
        print("Zur Sicherheit trotzdem nach dem Ab-/Anstecken:  python z10live.py check")
        return

    name, send = worked
    if name == "C":
        print("\n✔ Variante C wirkt – aber nur zusammen mit „02“, und das schreibt jedes Mal in den Flash.")
        print("   Für Live-Effekte mit vielen Bildern pro Sekunde ist das ungeeignet; den Geschwindigkeitstest lasse ich weg.")
        send(z, profile, original, block)
        time.sleep(1.0)
        print("\nUrsprüngliche Maske zurückgeschrieben. Bitte ab-/anstecken und  python z10live.py check")
        return
    # Bei B reicht „01 P“ einmal; pro Bild nur noch „10 P“ (01 merkt sich das aktive Profil dauerhaft)
    send = send_a
    print(f"\n✔ Variante {name} wirkt sofort. Jetzt die Geschwindigkeit:")
    for delay in (0.2, 0.1, 0.05):
        if not chase(z, profile, block, send, delay):
            return
        if not ask("Lief das Lauflicht sauber über 1 bis 0 (ohne Hänger oder Flackern)?"):
            print("   → das ist zu schnell; das vorige Tempo ist die Grenze.")
            break

    print("\nZweite Frage: Wird dabei etwas gespeichert? Maske jetzt lesen (90 P) …")
    now = z.read_mask(profile)
    print("   gelesene Maske:", [key_name(i) for i in range(128) if now[i]][:12])

    print("\nUrsprüngliche Maske zurück (auf dieselbe Weise, ohne Speichern) …")
    send(z, profile, original, block)
    time.sleep(1.0)
    alive(z)
    print("\nZum Schluss bitte: Tastatur ab- und wieder anstecken, dann  python z10live.py check")
    print("Und kurz notieren: Leuchtet nach dem Anstecken die alte Auswahl oder W A S D bzw. eine Zahl?")


def wasd(z: Z10Light):
    profile = z.status()[2]
    if not os.path.exists(STATE):
        with open(STATE, "w") as f:
            json.dump({"profile": profile, "mask": z.read_mask(profile).hex(), "block": z.read_block(profile).hex()}, f, indent=1)
        print(f"Ausgangszustand gesichert: {STATE}")
    send_a(z, profile, mask_of(WASD), b"")
    time.sleep(0.5)
    alive(z)
    print("Jetzt sollten nur W A S D leuchten. Bitte OHNE weiteren Befehl ab- und wieder anstecken.")
    print("  alte Auswahl leuchtet  → nichts gespeichert, Live-Effekte sind unbedenklich")
    print("  nur W A S D leuchtet   → 10 P wird gespeichert; dann  python z10live.py restore")


def check(z: Z10Light):
    if not os.path.exists(STATE):
        sys.exit("Kein gesicherter Ausgangszustand – erst „test“ ausführen.")
    with open(STATE) as f:
        d = json.load(f)
    profile = d["profile"]
    original = bytes.fromhex(d["mask"])
    now = z.read_mask(profile)
    if now[:128] == original[:128]:
        print("✔ Gespeicherte Maske = Stand vor dem Test. Die Live-Änderungen wurden NICHT dauerhaft gespeichert.")
    else:
        gone = [key_name(i) for i in range(128) if original[i] and not now[i]]
        new = [key_name(i) for i in range(128) if now[i] and not original[i]]
        print("✘ Die gespeicherte Maske weicht ab – die Live-Änderung ist im Flash gelandet.")
        print("   fehlt jetzt:", gone[:20], "…" if len(gone) > 20 else "")
        print("   neu an:     ", new[:20])
        print("   Zurücksetzen mit:  python z10live.py restore")


def restore(z: Z10Light):
    if not os.path.exists(STATE):
        sys.exit("Kein gesicherter Ausgangszustand.")
    with open(STATE) as f:
        d = json.load(f)
    profile = d["profile"]
    mask = bytes.fromhex(d["mask"])
    blocks = {n: z.read_block(n) for n in range(1, 6)}
    z.write_profile(profile, mask, blocks)
    print("Ursprüngliche Maske gespeichert. Die Datei z10live_state.json kann gelöscht werden.")


def main():
    if len(sys.argv) != 2 or sys.argv[1] not in ("test", "wasd", "check", "restore"):
        print(__doc__)
        sys.exit(1)
    z = Z10Light()
    try:
        {"test": test, "wasd": wasd, "check": check, "restore": restore}[sys.argv[1]](z)
    finally:
        z.close()


if __name__ == "__main__":
    main()
