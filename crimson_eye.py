"""
VOID 01 // CRIMSON EYE
ASCII kırmızı göz: mouse'u, yüzünü ve işaret parmağını takip eder.

Kurulum:
    pip install pygame numpy opencv-python mediapipe
Çalıştır:
    python crimson_eye.py

Tuşlar:
    1 AUTO (parmak > mouse > yüz)   2 MOUSE   3 YÜZ   4 PARMAK
    D ejderha gözü aç/kapa   B göz kırp   C kamera önizleme   ESC çıkış
"""
import math
import random
import sys
import threading
import time

import numpy as np
import pygame

try:
    import cv2
except Exception:
    cv2 = None
try:
    import mediapipe as mp
    HAS_MP = hasattr(mp, "solutions")
except Exception:
    mp = None
    HAS_MP = False

# ---------------------------------------------------------------- ayarlar
W, H = 1280, 720
CW, CH = 8, 12                      # bir ASCII hücresinin piksel boyutu
COLS, ROWS = W // CW, H // CH
RAMP = " .'`,:;-~=+*x%#&@"          # koyu -> parlak
EW, EH = 500.0, 215.0               # göz yarı genişlik / yarı yükseklik (px)
IRIS_R = 175.0
PUPIL_R = 62.0
CAM_INDEX = 0

# ---------------------------------------------------------------- gürültü
rng = np.random.default_rng(7)


def upsample(a, w, h):
    """Basit bilinear büyütme (x,y düzeninde)."""
    sx = np.linspace(0, a.shape[0] - 1, w)
    sy = np.linspace(0, a.shape[1] - 1, h)
    x0 = np.floor(sx).astype(int); x1 = np.minimum(x0 + 1, a.shape[0] - 1)
    y0 = np.floor(sy).astype(int); y1 = np.minimum(y0 + 1, a.shape[1] - 1)
    fx = (sx - x0)[:, None]; fy = (sy - y0)[None, :]
    top = a[x0][:, y0] * (1 - fx) + a[x1][:, y0] * fx
    bot = a[x0][:, y1] * (1 - fx) + a[x1][:, y1] * fx
    return top * (1 - fy) + bot * fy


def fbm(w, h, octaves=4):
    out = np.zeros((w, h), np.float32); amp = 1.0; tot = 0
    for o in range(octaves):
        s = 2 ** (o + 2)
        out += amp * upsample(rng.random((s + 1, max(2, s * h // w) + 1)), w, h)
        tot += amp; amp *= 0.5
    return out / tot


NOISE_A = fbm(COLS, ROWS)
NOISE_B = fbm(COLS, ROWS, 5)
VEINS = np.abs(np.sin(fbm(COLS, ROWS, 5) * 38.0))
ANG_NOISE = np.convolve(rng.random(720), np.ones(5) / 5, mode="same").astype(np.float32)

# hücre merkezlerinin piksel koordinatları (göz merkezine göre)
gx = ((np.arange(COLS) + 0.5) * CW - W / 2)[:, None].astype(np.float32) * np.ones((1, ROWS), np.float32)
gy = ((np.arange(ROWS) + 0.5) * CH - H / 2 + 10)[None, :].astype(np.float32) * np.ones((COLS, 1), np.float32)


# ---------------------------------------------------------------- takip
class Tracker(threading.Thread):
    """Kamerada yüz ve işaret parmağı ucunu bulur (0..1 aynalı koordinat)."""

    def __init__(self):
        super().__init__(daemon=True)
        self.face = None; self.face_t = 0
        self.hand = None; self.hand_t = 0
        self.preview = None
        self.status = "KAMERA YOK"
        self.running = True

    def run(self):
        if cv2 is None:
            self.status = "opencv yok"; return
        cap = cv2.VideoCapture(CAM_INDEX)
        if not cap.isOpened():
            self.status = "kamera açılamadı"; return
        cap.set(cv2.CAP_PROP_FRAME_WIDTH, 640); cap.set(cv2.CAP_PROP_FRAME_HEIGHT, 480)
        if HAS_MP:
            fd = mp.solutions.face_detection.FaceDetection(model_selection=0, min_detection_confidence=0.5)
            hd = mp.solutions.hands.Hands(max_num_hands=1, model_complexity=0,
                                          min_detection_confidence=0.6, min_tracking_confidence=0.5)
            self.status = "mediapipe"
        else:
            casc = cv2.CascadeClassifier(cv2.data.haarcascades + "haarcascade_frontalface_default.xml")
            self.status = "haar (parmak için mediapipe kur)"
        while self.running:
            ok, frame = cap.read()
            if not ok:
                time.sleep(0.02); continue
            frame = cv2.flip(frame, 1)                    # ayna: sola gidince göz de sola bakar
            rgb = cv2.cvtColor(frame, cv2.COLOR_BGR2RGB)
            now = time.time()
            if HAS_MP:
                rgb.flags.writeable = False
                fr = fd.process(rgb)
                if fr.detections:
                    b = fr.detections[0].location_data.relative_bounding_box
                    self.face = (b.xmin + b.width / 2, b.ymin + b.height * 0.4); self.face_t = now
                hr = hd.process(rgb)
                if hr.multi_hand_landmarks:
                    tip = hr.multi_hand_landmarks[0].landmark[8]   # işaret parmağı ucu
                    self.hand = (tip.x, tip.y); self.hand_t = now
            else:
                gray = cv2.cvtColor(frame, cv2.COLOR_BGR2GRAY)
                faces = casc.detectMultiScale(gray, 1.2, 5, minSize=(60, 60))
                if len(faces):
                    x, y, w, h = max(faces, key=lambda f: f[2] * f[3])
                    self.face = ((x + w / 2) / frame.shape[1], (y + h * 0.4) / frame.shape[0]); self.face_t = now
            small = cv2.resize(rgb, (192, 144))
            if self.hand and now - self.hand_t < 0.3:
                cv2.circle(small, (int(self.hand[0] * 192), int(self.hand[1] * 144)), 5, (255, 40, 30), -1)
            if self.face and now - self.face_t < 0.5:
                cv2.circle(small, (int(self.face[0] * 192), int(self.face[1] * 144)), 7, (255, 200, 60), 2)
            self.preview = small
        cap.release()


# ---------------------------------------------------------------- glif atlası
def build_atlas(font):
    atlas = np.zeros((len(RAMP), CW, CH), np.float32)
    for i, ch in enumerate(RAMP):
        s = font.render(ch, True, (255, 255, 255))
        surf = pygame.Surface((CW, CH)); surf.fill((0, 0, 0))
        surf.blit(s, ((CW - s.get_width()) // 2, (CH - s.get_height()) // 2))
        atlas[i] = pygame.surfarray.array3d(surf)[:, :, 0] / 255.0
    return atlas


def compose(level, color, atlas):
    g = atlas[level]                                  # (COLS,ROWS,CW,CH)
    g = g.transpose(0, 2, 1, 3)                       # (COLS,CW,ROWS,CH)
    img = g[..., None] * color[:, None, :, None, :]   # (COLS,CW,ROWS,CH,3)
    return np.clip(img.reshape(W, H, 3), 0, 255).astype(np.uint8)


# ---------------------------------------------------------------- göz
def render_eye(t, ix, iy, openness, dragon, particles):
    x, y = gx, gy
    nx = np.clip(x / EW, -1.2, 1.2)
    lidshape = np.clip(1 - nx ** 2, 0, None) ** 0.85
    top = -EH * 1.05 * openness * lidshape + 18 * (1 - openness)
    bot = EH * 0.8 * openness * lidshape ** 1.1 + 18 * (1 - openness)
    inside = (np.abs(x) < EW) & (y > top) & (y < bot)

    bright = np.zeros((COLS, ROWS), np.float32)
    color = np.zeros((COLS, ROWS, 3), np.float32)

    # --- göz kapağı derisi / kirpikler
    e = (x / (EW * 1.18)) ** 2 + ((y + 20) / (EH * 1.75)) ** 2
    skin = (e < 1.0) & ~inside
    sk = np.clip((1 - e) * 1.6, 0, 1) * (0.35 + 0.65 * NOISE_B)
    lash_zone = (y < top) & (y > top - 55) & (np.abs(x) < EW * 1.05)
    lashes = lash_zone * (np.abs(np.sin(x * 0.05 + y * 0.03 + NOISE_A * 25)) > 0.8) * (0.5 + 0.5 * NOISE_B)
    crease = np.exp(-((y - (top - 75)) / 14) ** 2) * (np.abs(x) < EW * 0.9) * 0.7
    skin_b = np.where(skin, np.maximum(sk * 0.75, np.maximum(lashes, crease)), 0)
    bright += skin_b
    color += skin_b[..., None] * np.array([230, 35, 25], np.float32)

    # --- sklera (beyaz kısım): soluk turuncu + damarlar + köşe gölgesi
    corner = np.clip(1 - np.abs(nx) ** 3, 0, 1)
    rim = np.clip((np.minimum(y - top, bot - y)) / 40, 0, 1)
    vein = (VEINS < 0.18) & (NOISE_A > 0.45)
    sc_b = (0.6 + 0.4 * NOISE_B) * (0.35 + 0.65 * corner) * (0.55 + 0.45 * rim)
    sc_col = np.where(vein[..., None], [255, 40, 25], [255, 150, 95]).astype(np.float32)
    sc_col = sc_col * (0.55 + 0.45 * corner)[..., None]
    sc_col[..., 1:] *= (0.4 + 0.6 * rim)[..., None]

    # --- iris
    dx, dy = x - ix, y - iy
    r = np.sqrt(dx * dx + dy * dy)
    a = np.arctan2(dy, dx)
    iris = (r < IRIS_R) & inside
    an = ANG_NOISE[((a + math.pi) / (2 * math.pi) * 719).astype(int)]
    streak = 0.5 + 0.5 * np.sin(a * 46 + an * 14 + r * 0.02)
    rn = r / IRIS_R
    limbal = np.clip((rn - 0.82) / 0.18, 0, 1)
    collar = np.exp(-((r - PUPIL_R * 1.55) / 14) ** 2)
    pulse = 1 + 0.06 * math.sin(t * 2.3)
    if dragon > 0.5:
        ir_b = 0.75 + 0.25 * streak * (1 - dragon * 0.6) - limbal * 0.35
    else:
        ir_b = 0.65 + 0.35 * streak - limbal * 0.5 - collar * 0.3
    ir_b = np.clip(ir_b + 0.12 * math.sin(t * 3), 0.05, 1)

    # göz bebeği: yuvarlak -> dikey yarık (ejderha)
    pw = PUPIL_R * pulse * (1 - dragon) + PUPIL_R * 0.16 * dragon
    ph = PUPIL_R * pulse * (1 - dragon) + IRIS_R * 0.62 * dragon
    pupil = ((dx / pw) ** 2 + (dy / ph) ** 2) < 1
    ir_b = np.where(pupil, 0.0, ir_b)
    # parlama (pencere yansıması)
    hx, hy = ix - IRIS_R * 0.28, iy - IRIS_R * 0.42
    hl = (np.abs(x - hx) < 22) & (np.abs(y - hy) < 26)
    pane = (np.abs(x - hx) < 3) | (np.abs(y - hy) < 3)
    hl = hl & ~pane & inside

    eye_b = np.where(iris, ir_b, sc_b)
    eye_col = np.where(iris[..., None], np.array([255, 28, 18], np.float32), sc_col)
    eye_b = np.where(hl, 1.0, eye_b)
    eye_col = np.where(hl[..., None], np.array([255, 225, 190], np.float32), eye_col)
    bright = np.where(inside, eye_b, bright)
    color = np.where(inside[..., None], eye_col * (0.4 + 0.6 * eye_b)[..., None], color)

    # --- uçuşan parçacıklar
    for p in particles:
        ci, cj = int((p[0] + W / 2) / CW), int((p[1] + H / 2) / CH)
        if 0 <= ci < COLS and 0 <= cj < ROWS and not inside[ci, cj]:
            bright[ci, cj] = max(bright[ci, cj], p[4]); color[ci, cj] = (255 * p[4], 30, 20)

    # titreşim (CRT hissi)
    bright = bright + (rng.random((COLS, ROWS), dtype=np.float32) - 0.5) * 0.08
    level = np.clip(bright * (len(RAMP) - 1), 0, len(RAMP) - 1).astype(np.int32)
    return level, color


# ---------------------------------------------------------------- ana döngü
def main():
    pygame.init()
    screen = pygame.display.set_mode((W, H))
    pygame.display.set_caption("VOID // CRIMSON EYE")
    font = pygame.font.SysFont("consolas,couriernew,dejavusansmono,monospace", 12, bold=True)
    hud = pygame.font.SysFont("consolas,couriernew,dejavusansmono,monospace", 14, bold=True)
    atlas = build_atlas(font)
    clock = pygame.time.Clock()

    tracker = Tracker(); tracker.start()
    mode = "AUTO"; dragon_forced = None; show_cam = True
    ix = iy = 0.0; look_x = look_y = 0.0
    dragon = 0.0
    next_blink = time.time() + random.uniform(2, 5); blink_t = -1
    last_mouse = (0, 0); mouse_t = 0
    particles = [[random.uniform(-W / 2, W / 2), random.uniform(-H / 2, H / 2),
                  random.uniform(-15, 15), random.uniform(-25, -5), random.uniform(0.2, 0.9)] for _ in range(70)]
    t0 = time.time()

    while True:
        now = time.time(); t = now - t0
        dt = clock.tick(60) / 1000.0
        for ev in pygame.event.get():
            if ev.type == pygame.QUIT or (ev.type == pygame.KEYDOWN and ev.key == pygame.K_ESCAPE):
                tracker.running = False; pygame.quit(); sys.exit()
            if ev.type == pygame.KEYDOWN:
                if ev.key == pygame.K_1: mode = "AUTO"
                if ev.key == pygame.K_2: mode = "MOUSE"
                if ev.key == pygame.K_3: mode = "YUZ"
                if ev.key == pygame.K_4: mode = "PARMAK"
                if ev.key == pygame.K_d:
                    dragon_forced = None if dragon_forced else True
                if ev.key == pygame.K_b: blink_t = now
                if ev.key == pygame.K_c: show_cam = not show_cam

        mp_ = pygame.mouse.get_pos()
        if mp_ != last_mouse:
            last_mouse = mp_; mouse_t = now

        hand_ok = tracker.hand and now - tracker.hand_t < 0.35
        face_ok = tracker.face and now - tracker.face_t < 0.6
        mouse_ok = now - mouse_t < 2.0

        target = None; src = "ARIYOR"
        def from_norm(p, gain=1.4):
            return ((p[0] - 0.5) * 2 * gain, (p[1] - 0.5) * 2 * gain)
        mouse_vec = ((mp_[0] - W / 2) / (W / 2), (mp_[1] - H / 2) / (H / 2))
        if mode == "MOUSE":
            target, src = mouse_vec, "MOUSE"
        elif mode == "YUZ" and face_ok:
            target, src = from_norm(tracker.face, 1.8), "YUZ"
        elif mode == "PARMAK" and hand_ok:
            target, src = from_norm(tracker.hand), "PARMAK"
        elif mode == "AUTO":
            if hand_ok: target, src = from_norm(tracker.hand), "PARMAK"
            elif mouse_ok: target, src = mouse_vec, "MOUSE"
            elif face_ok: target, src = from_norm(tracker.face, 1.8), "YUZ"
        if target is None:   # boşta: etrafa bakınır
            target = (math.sin(t * 0.7) * 0.6 + math.sin(t * 1.9) * 0.2, math.sin(t * 0.5 + 1) * 0.4)

        tx = max(-1, min(1, target[0])); ty = max(-1, min(1, target[1]))
        k = 1 - math.exp(-dt * 12)
        look_x += (tx - look_x) * k; look_y += (ty - look_y) * k
        ix = look_x * (EW - IRIS_R) * 0.75
        iy = look_y * EH * 0.35

        want_dragon = dragon_forced if dragon_forced is not None else (src == "PARMAK")
        dragon += ((1.0 if want_dragon else 0.0) - dragon) * (1 - math.exp(-dt * 5))

        # göz kırpma
        if now > next_blink and blink_t < 0:
            blink_t = now
        openness = 1.0
        if blink_t > 0:
            p = (now - blink_t) / 0.2
            if p >= 1:
                blink_t = -1; next_blink = now + random.uniform(2.5, 6)
            else:
                openness = 1 - 0.95 * math.sin(math.pi * p)

        for p in particles:
            p[0] += p[2] * dt; p[1] += p[3] * dt
            if p[1] < -H / 2: p[1] = H / 2; p[0] = random.uniform(-W / 2, W / 2)

        level, color = render_eye(t, ix, iy, openness, dragon, particles)
        pygame.surfarray.blit_array(screen, compose(level, color, atlas))

        # HUD
        red = (255, 40, 30); dim = (170, 30, 25)
        screen.blit(hud.render("VOID  01  CRIMSON EYE", True, red), (16, 12))
        det = src != "ARIYOR"
        screen.blit(hud.render(("HEDEF: " + src) if det else "HEDEF ARANIYOR", True, red if det else dim), (16, 30))
        screen.blit(hud.render(f"{clock.get_fps():.0f} FPS   MOD: {mode}", True, dim), (W - 230, 12))
        screen.blit(hud.render("1 AUTO  2 MOUSE  3 YUZ  4 PARMAK   D EJDERHA  B KIRP  C KAMERA  ESC",
                               True, dim), (16, H - 24))
        screen.blit(hud.render("KAMERA: " + tracker.status, True, dim), (W - 330, H - 24))
        if show_cam and tracker.preview is not None:
            surf = pygame.surfarray.make_surface(tracker.preview.swapaxes(0, 1))
            screen.blit(surf, (W - 208, 40)); pygame.draw.rect(screen, dim, (W - 208, 40, 192, 144), 1)
        pygame.display.flip()


if __name__ == "__main__":
    main()
