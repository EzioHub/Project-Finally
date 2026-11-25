export type VaultEmblemMode = 'idle' | 'deriving' | 'locked' | 'verified'
export type VaultEmblemSize = 'sm' | 'md' | 'lg'
export type VaultEmblemTheme = 'dark' | 'light'

export interface EmblemPalette {
  shieldMetal: number
  shieldRoughness: number
  shieldMetalness: number
  rimChrome: number
  chevronMetal: number
  chevronEmissive: number
  glassTint: number
  coreOrb: number
  coreEmissiveIntensity: number
  ringMetal: number
  keyLight: number
  keyIntensity: number
  rimLight: number
  rimIntensity: number
  shadowColor: number
  shadowOpacity: number
  envIntensity: number
}

export interface EmblemMotion {
  ringSpeed: number
  yawSwing: number
  pitchSwing: number
  floatAmp: number
  pulseFreq: number
  pulseBoost: number
}

export const EMBLEM_PALETTES: Record<VaultEmblemTheme, EmblemPalette> = {
  dark: {
    shieldMetal: 0x16161b,
    shieldRoughness: 0.2,
    shieldMetalness: 0.9,
    rimChrome: 0xd4d4dc,
    chevronMetal: 0xe4e4ec,
    chevronEmissive: 0x18181f,
    glassTint: 0x14171a,
    coreOrb: 0x22c55e,
    coreEmissiveIntensity: 0.95,
    ringMetal: 0xa1a1aa,
    keyLight: 0xffffff,
    keyIntensity: 2.25,
    rimLight: 0xd4d4e0,
    rimIntensity: 2.1,
    shadowColor: 0x000000,
    shadowOpacity: 0.62,
    envIntensity: 1.35,
  },
  light: {
    shieldMetal: 0x18181d,
    shieldRoughness: 0.2,
    shieldMetalness: 0.84,
    rimChrome: 0xe4e4e7,
    chevronMetal: 0x16a34a,
    chevronEmissive: 0x052e16,
    glassTint: 0xe4e7eb,
    coreOrb: 0x22c55e,
    coreEmissiveIntensity: 0.65,
    ringMetal: 0x52525b,
    keyLight: 0xffffff,
    keyIntensity: 2.3,
    rimLight: 0xd4d4dc,
    rimIntensity: 1.5,
    shadowColor: 0x09090b,
    shadowOpacity: 0.2,
    envIntensity: 1.45,
  },
}

export const EMBLEM_MOTION: Record<VaultEmblemMode, EmblemMotion> = {
  idle: {
    ringSpeed: 0.68,
    yawSwing: 0.46,
    pitchSwing: 0.12,
    floatAmp: 0.13,
    pulseFreq: 1.7,
    pulseBoost: 0.4,
  },
  deriving: {
    ringSpeed: 2.85,
    yawSwing: 0.58,
    pitchSwing: 0.16,
    floatAmp: 0.16,
    pulseFreq: 5.8,
    pulseBoost: 0.95,
  },
  locked: {
    ringSpeed: 0.22,
    yawSwing: 0.24,
    pitchSwing: 0.07,
    floatAmp: 0.08,
    pulseFreq: 1.1,
    pulseBoost: 0.18,
  },
  verified: {
    ringSpeed: 0.88,
    yawSwing: 0.38,
    pitchSwing: 0.1,
    floatAmp: 0.12,
    pulseFreq: 2.2,
    pulseBoost: 0.58,
  },
}

export function resolveEmblemTheme(
  root: Element | null = typeof document !== 'undefined' ? document.documentElement : null,
): VaultEmblemTheme {
  if (!root) return 'dark'
  if (root.getAttribute('data-theme') === 'light' || root.classList.contains('theme-light')) {
    return 'light'
  }
  return 'dark'
}

export function hasWebGLSupport(): boolean {
  if (typeof document === 'undefined') return false
  try {
    const canvas = document.createElement('canvas')
    return Boolean(
      canvas.getContext('webgl2') ||
        canvas.getContext('webgl') ||
        canvas.getContext('experimental-webgl'),
    )
  } catch {
    return false
  }
}
