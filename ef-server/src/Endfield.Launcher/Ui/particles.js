/* ============================================================================
 * EndfieldCS V2 Deep-Space Dijiang Launcher — 60fps Lightweight Particle Engine
 * Presets:
 *   - dijiang_dark : Deep-space starlight motes, silver micro-diamonds & subtle
 *                    Endfield Volt Yellow (#FFE600) originium energy sparks
 *   - talos_light  : Glacial Talos-II frost glints, crystal bokeh & champagne specks
 * 100% Offline: Pure Canvas 2D, zero external dependencies. Auto-pauses when hidden.
 * ============================================================================ */

(function attachEndfieldParticles(global) {
  "use strict";

  function rand(min, max) {
    return min + Math.random() * (max - min);
  }

  function pick(arr) {
    return arr[Math.floor(Math.random() * arr.length)];
  }

  class LauncherParticles {
    constructor(canvas) {
      this.canvas = canvas;
      this.ctx = canvas ? canvas.getContext("2d") : null;
      this.preset = "dijiang_dark";
      this.enabled = true;
      this.pausedByVisibility = false;
      this.width = 1140;
      this.height = 634;
      this.dpr = Math.min(global.devicePixelRatio || 1, 2);
      this.particles = [];
      this.rafId = 0;
      this.lastTime = 0;
      this.pointerX = 0;
      this.pointerY = 0;

      this._onVisibility = () => {
        this.pausedByVisibility = Boolean(document.hidden);
        if (!this.pausedByVisibility && this.enabled && !this.rafId) {
          this.lastTime = 0;
          this.start();
        }
      };
      document.addEventListener("visibilitychange", this._onVisibility);

      if (this.canvas && this.ctx) {
        this.resize();
        this.seed();
        this.start();
      }
    }

    resize() {
      if (!this.canvas || !this.ctx) return;
      const rect = this.canvas.getBoundingClientRect();
      this.width = Math.max(320, Math.round(rect.width || 1140));
      this.height = Math.max(200, Math.round(rect.height || 634));
      this.dpr = Math.min(global.devicePixelRatio || 1, 2);
      this.canvas.width = Math.round(this.width * this.dpr);
      this.canvas.height = Math.round(this.height * this.dpr);
      this.ctx.setTransform(this.dpr, 0, 0, this.dpr, 0, 0);
    }

    setPreset(preset) {
      const next = preset === "talos_light" ? "talos_light" : "dijiang_dark";
      if (this.preset === next && this.particles.length > 0) return;
      this.preset = next;
      this.seed();
    }

    setEnabled(enabled) {
      this.enabled = Boolean(enabled);
      if (!this.enabled && this.ctx) {
        this.ctx.clearRect(0, 0, this.width, this.height);
      }
      if (this.enabled && !this.pausedByVisibility && !this.rafId) {
        this.lastTime = 0;
        this.start();
      }
    }

    setPointerOffset(nx, ny) {
      this.pointerX = Number.isFinite(nx) ? nx : 0;
      this.pointerY = Number.isFinite(ny) ? ny : 0;
    }

    seed() {
      this.particles = [];
      const count = this.preset === "talos_light" ? 30 : 38;
      for (let i = 0; i < count; i += 1) {
        this.particles.push(this.createParticle(true));
      }
    }

    createParticle(randomY) {
      const w = this.width;
      const h = this.height;

      if (this.preset === "talos_light") {
        const roll = Math.random();
        const kind = roll < 0.34 ? "bokeh" : roll < 0.78 ? "diamond" : "star";
        const isGold = Math.random() < 0.24;
        return {
          kind,
          x: rand(0, w),
          y: randomY ? rand(0, h) : h + rand(12, 46),
          vx: rand(-5, 11),
          vy: kind === "bokeh" ? rand(-15, -6) : rand(-20, -8),
          size: kind === "bokeh" ? rand(10, 26) : kind === "star" ? rand(3.5, 7.2) : rand(3, 6.2),
          rot: rand(0, Math.PI * 2),
          vrot: rand(-0.32, 0.32),
          phase: rand(0, Math.PI * 2),
          twinkleSpeed: rand(1.4, 2.8),
          alpha: kind === "bokeh" ? rand(0.11, 0.24) : rand(0.28, 0.64),
          color: isGold
            ? pick(["#facc15", "#eab308", "#fef08a"])
            : pick(["#ffffff", "#e2eeff", "#93c5fd", "#cbd5e1"])
        };
      }

      // Default: dijiang_dark (Deep-Space Dijiang starlight + surgical Volt Yellow originium sparks)
      const roll = Math.random();
      const kind = roll < 0.26 ? "bokeh" : roll < 0.62 ? "diamond" : "star";
      const isVolt = Math.random() < 0.30;
      return {
        kind,
        x: rand(0, w),
        y: randomY ? rand(0, h) : h + rand(12, 48),
        vx: rand(-6, 9),
        vy: kind === "bokeh" ? rand(-14, -5) : rand(-22, -7),
        size: kind === "bokeh" ? rand(9, 24) : kind === "star" ? rand(3.2, 7.5) : rand(2.6, 5.8),
        rot: rand(0, Math.PI * 2),
        vrot: rand(-0.36, 0.36),
        phase: rand(0, Math.PI * 2),
        twinkleSpeed: rand(1.3, 3.0),
        alpha: kind === "bokeh" ? rand(0.08, 0.20) : isVolt ? rand(0.40, 0.86) : rand(0.26, 0.72),
        color: isVolt
          ? pick(["#FFE600", "#FFF066", "#FFD000"])
          : pick(["#F8FAFC", "#CBD5E1", "#93C5FD", "#E2E8F0"])
      };
    }

    start() {
      if (this.rafId) return;
      const tick = (now) => {
        if (!this.enabled || this.pausedByVisibility) {
          this.rafId = 0;
          return;
        }
        if (!this.lastTime) this.lastTime = now;
        const dt = Math.min(0.05, Math.max(0.001, (now - this.lastTime) / 1000));
        this.lastTime = now;
        this.update(dt, now / 1000);
        this.render(now / 1000);
        this.rafId = global.requestAnimationFrame(tick);
      };
      this.rafId = global.requestAnimationFrame(tick);
    }

    update(dt, t) {
      const w = this.width;
      const h = this.height;
      const windX = this.pointerX * 12;
      const windY = this.pointerY * 5;

      for (let i = 0; i < this.particles.length; i += 1) {
        const p = this.particles[i];
        p.phase += dt * 1.1;
        p.rot += p.vrot * dt;
        p.x += (p.vx + Math.sin(p.phase + t * 0.28) * 7 + windX * 0.55) * dt;
        p.y += (p.vy + windY * 0.35) * dt;

        if (p.y < -48 || p.x > w + 56 || p.x < -56) {
          this.particles[i] = this.createParticle(false);
        }
      }
    }

    drawDiamond(ctx, p, t) {
      const pulse = 0.5 + 0.5 * Math.sin(t * p.twinkleSpeed + p.phase);
      const s = p.size * (0.78 + pulse * 0.32);
      ctx.save();
      ctx.translate(p.x, p.y);
      ctx.rotate(p.rot * 0.45);
      ctx.globalAlpha = p.alpha * (0.45 + 0.55 * pulse);
      ctx.fillStyle = p.color;
      ctx.beginPath();
      ctx.moveTo(0, -s);
      ctx.lineTo(s * 0.58, 0);
      ctx.lineTo(0, s);
      ctx.lineTo(-s * 0.58, 0);
      ctx.closePath();
      ctx.fill();
      ctx.restore();
    }

    drawStar(ctx, p, t) {
      const pulse = 0.45 + 0.55 * Math.sin(t * p.twinkleSpeed + p.phase);
      const r = p.size * (0.70 + pulse * 0.44);
      const inner = r * 0.22;
      ctx.save();
      ctx.translate(p.x, p.y);
      ctx.rotate(p.rot * 0.35);
      ctx.globalAlpha = p.alpha * (0.42 + 0.58 * pulse);
      ctx.fillStyle = p.color;
      ctx.beginPath();
      for (let i = 0; i < 8; i += 1) {
        const rad = i % 2 === 0 ? r : inner;
        const a = (i * Math.PI) / 4;
        const px = Math.cos(a) * rad;
        const py = Math.sin(a) * rad;
        if (i === 0) ctx.moveTo(px, py);
        else ctx.lineTo(px, py);
      }
      ctx.closePath();
      ctx.fill();
      ctx.restore();
    }

    drawBokeh(ctx, p, t) {
      const pulse = 0.72 + 0.28 * Math.sin(t * 1.25 + p.phase);
      const r = p.size * pulse;
      ctx.save();
      ctx.globalAlpha = p.alpha * pulse;
      const g = ctx.createRadialGradient(p.x, p.y, 0, p.x, p.y, r);
      g.addColorStop(0, p.color);
      g.addColorStop(0.5, p.color);
      g.addColorStop(1, "rgba(255, 255, 255, 0)");
      ctx.fillStyle = g;
      ctx.beginPath();
      ctx.arc(p.x, p.y, r, 0, Math.PI * 2);
      ctx.fill();
      ctx.restore();
    }

    render(t) {
      if (!this.ctx) return;
      const ctx = this.ctx;
      ctx.clearRect(0, 0, this.width, this.height);
      for (let i = 0; i < this.particles.length; i += 1) {
        const p = this.particles[i];
        if (p.kind === "diamond") {
          this.drawDiamond(ctx, p, t);
        } else if (p.kind === "bokeh") {
          this.drawBokeh(ctx, p, t);
        } else {
          this.drawStar(ctx, p, t);
        }
      }
    }
  }

  global.EF_PARTICLES = {
    LauncherParticles
  };
})(window);
