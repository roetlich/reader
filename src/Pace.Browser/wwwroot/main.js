import { dotnet } from './_framework/dotnet.js';

let motionListener;
let releaseMotion;
globalThis.pace = {
    pageBase: () => new URL('.', document.baseURI).href,
    mobileLayout: () => navigator.userAgentData?.mobile === true || matchMedia('(pointer: coarse)').matches,
    onBackground(pause) {
        window.addEventListener('blur', pause);
        document.addEventListener('visibilitychange', () => { if (document.hidden) pause(); });
    },
    hasMotion: () => window.isSecureContext && typeof DeviceMotionEvent !== 'undefined',
    screenDegrees: () => screen.orientation?.angle ?? window.orientation ?? 0,
    async watchMotion(accelerate, rotate) {
        if (!globalThis.pace.hasMotion()) return;
        const radians = Math.PI / 180;
        const listener = ({ acceleration, rotationRate }) => {
            if (rotationRate?.alpha == null && rotationRate?.beta == null && rotationRate?.gamma == null &&
                acceleration?.x == null && acceleration?.y == null && acceleration?.z == null) return;
            accelerate(acceleration?.x ?? 0, acceleration?.y ?? 0, acceleration?.z ?? 0);
            rotate((rotationRate?.beta ?? 0) * radians, (rotationRate?.gamma ?? 0) * radians, (rotationRate?.alpha ?? 0) * radians);
        };
        motionListener = listener;
        releaseMotion = () => {
            accelerate.dispose?.();
            rotate.dispose?.();
        };
        try {
            if (typeof DeviceMotionEvent.requestPermission === 'function' &&
                await DeviceMotionEvent.requestPermission() !== 'granted') return;
            if (listener === motionListener) window.addEventListener('devicemotion', listener);
        } catch { /* Permission denied or the device has no motion sensor. */ }
    },
    stopMotion() {
        if (motionListener) window.removeEventListener('devicemotion', motionListener);
        motionListener = undefined;
        releaseMotion?.();
        releaseMotion = undefined;
    }
};

const runtime = await dotnet.create();

// Avalonia 12.2 divides the canvas backing size by devicePixelRatio, but pointer
// coordinates are CSS pixels. When the browser reports a different pixel ratio
// for the canvas, use Avalonia's CSS-size fallback (AvaloniaUI/Avalonia#19410).
function canvasSize(entry) {
    const pixels = entry.devicePixelContentBoxSize?.[0];
    if (!pixels || !entry.target.matches('#out > canvas.avalonia-canvas')) return entry;
    const { width, height } = entry.contentRect;
    if (Math.abs(pixels.inlineSize - width * devicePixelRatio) <= 1 &&
        Math.abs(pixels.blockSize - height * devicePixelRatio) <= 1) return entry;
    return { target: entry.target, contentRect: entry.contentRect };
}

// Only the observers constructed while the app starts need this correction.
const Resize = globalThis.ResizeObserver;
globalThis.ResizeObserver = class extends Resize {
    constructor(callback) {
        super((entries, observer) => callback(entries.map(canvasSize), observer));
    }
};
try {
    await runtime.runMain(runtime.getConfig().mainAssemblyName, []);
} finally {
    globalThis.ResizeObserver = Resize;
}
