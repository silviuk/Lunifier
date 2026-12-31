// Coordinates stay in the compositor. Preparation never authorizes switching.
export class Gate {
    constructor() {
        this.until = 0;
        this.away = null;
        this.held = null;
        this.first = null;
        this.inside = false;
    }

    sample(config, x, y, now, prepare, state = 0) {
        if (this.away) {
            if (Math.hypot(x - this.away.x, y - this.away.y) > 50) {
                this.away = null;
                this.until = now + config.cooldown;
                prepare?.();
            }
            return null;
        }
        // Clutter button masks 1–5 and Control / Shift / Alt / Super.
        const required = config.modifier ?? 0;
        const held = (state & (1|4|8|64|128)) | ((state & (1<<26)) ? 64 : 0);
        const blocked = (state & 0x1f00) || (required && held !== [0,4,1,8,64][required]);
        if (blocked) this.first = null;
        const m = config.outputs.find(r => x >= r.x && x < r.x+r.w && y >= r.y && y < r.y+r.h);
        if (!m) return this.leave();
        const a = x-m.x, b = y-m.y;
        const side = a === 0 ? 'left' : a === m.w-1 ? 'right' :
            b === 0 ? 'top' : b === m.h-1 ? 'bottom' : null;
        const ratio = side === 'left' || side === 'right' ? b/m.h : a/m.w;
        if (!side || !m.sides.includes(side) || Math.abs(ratio-0.5)*200 > config.span)
            return this.leave();
        if (blocked) {
            this.held = null;
            this.inside = true;
            return null;
        }
        if (now < this.until) return null;
        const key = m.id + ':' + side;
        if (this.inside) return null;
        if (this.held !== key) {
            this.held = key;
            this.since = now;
            prepare?.();
            return null;
        }
        if (now-this.since < (config.twice ? Math.min(100,config.delay) : config.delay)) return null;
        if (config.twice && (this.first !== key || now-this.knock > config.interval)) {
            this.first = key;
            this.knock = now;
            this.inside = true;
            return null;
        }
        this.first = null;
        this.held = null;
        this.away = {x, y};
        return [m.id, side, ratio];
    }

    leave() {
        this.held = null;
        this.inside = false;
        return null;
    }
}
