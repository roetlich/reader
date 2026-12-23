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
            if (rotationRate?.beta == null) return;
            accelerate(acceleration?.x ?? 0, acceleration?.y ?? 0, acceleration?.z ?? 0);
            rotate(rotationRate.beta * radians, rotationRate.gamma * radians, rotationRate.alpha * radians);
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
await runtime.runMain(runtime.getConfig().mainAssemblyName, []);
