/*
  Geometry for FingerprintSigil, kept apart from the component so it can be
  unit-tested and so the component file only exports components.

  The 32 hex digits of the SHA-256 SPKI fingerprint (8 groups of 4) become:
  - outer ring: 32 calibration ticks, one per hex digit, length = digit value
    (digits >= c are flagged "hot" and cut in the accent colour as landmarks)
  - inner plate: an 8-point polygon, radius per vertex from bytes 1..8,
    rotated by byte 0
  - core notch: angle from byte 15
*/

export const C = 50

function polar(r: number, deg: number) {
  const a = ((deg - 90) * Math.PI) / 180
  return [C + r * Math.cos(a), C + r * Math.sin(a)] as const
}

export function sigilGeometry(fingerprint: string) {
  const hexDigits = fingerprint.toLowerCase().replace(/[^0-9a-f]/g, '')
  if (hexDigits.length < 32) return null
  const digits = [...hexDigits.slice(0, 32)].map((d) => parseInt(d, 16))
  const bytes = Array.from({ length: 16 }, (_, i) => digits[i * 2] * 16 + digits[i * 2 + 1])

  const ticks = digits.map((d, i) => {
    const deg = (i * 360) / 32
    const [x1, y1] = polar(45, deg)
    const [x2, y2] = polar(45 - (3 + d * 0.95), deg)
    return { x1, y1, x2, y2, hot: d >= 12 }
  })

  const rot = (bytes[0] / 255) * 45
  const poly = Array.from({ length: 8 }, (_, j) => {
    const r = 11 + (bytes[j + 1] / 255) * 15
    const [x, y] = polar(r, rot + j * 45)
    return `${x.toFixed(2)},${y.toFixed(2)}`
  }).join(' ')

  const notch = (bytes[15] / 255) * 360
  const [nx, ny] = polar(6.5, notch)

  return { ticks, poly, nx, ny }
}
