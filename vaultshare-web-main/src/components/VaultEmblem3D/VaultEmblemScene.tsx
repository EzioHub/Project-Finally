import { useEffect, useRef } from 'react'
import * as THREE from 'three'
import {
  EMBLEM_MOTION,
  EMBLEM_PALETTES,
  resolveEmblemTheme,
  type VaultEmblemMode,
  type VaultEmblemTheme,
} from './config'
import s from './VaultEmblem3D.module.css'

interface Props {
  mode: VaultEmblemMode
  interactive: boolean
  onError?: () => void
}

/**
 * Custom procedural studio lightbox environment for crisp Apple/Linear-grade
 * metallic specular ribbons across curved bevels (100% CSP-safe, zero external HDRIs).
 */
function createStudioEnvironment(renderer: THREE.WebGLRenderer): THREE.WebGLRenderTarget {
  const pmrem = new THREE.PMREMGenerator(renderer)
  pmrem.compileEquirectangularShader()

  const envScene = new THREE.Scene()
  envScene.background = new THREE.Color(0x060a0b)

  const addPanel = (
    w: number,
    h: number,
    color: number,
    intensity: number,
    pos: [number, number, number],
    look: [number, number, number] = [0, 0, 0],
  ) => {
    const geo = new THREE.PlaneGeometry(w, h)
    const mat = new THREE.MeshBasicMaterial({
      color: new THREE.Color(color).multiplyScalar(intensity),
      side: THREE.DoubleSide,
    })
    const mesh = new THREE.Mesh(geo, mat)
    mesh.position.set(...pos)
    mesh.lookAt(...look)
    envScene.add(mesh)
    return { geo, mat }
  }

  const parts = [
    // Primary overhead studio softbox ribbon
    addPanel(14, 3.6, 0xffffff, 2.7, [0, 8.5, 2.5]),
    // Upper-left cool silver titanium fill softbox
    addPanel(8, 10, 0xe4e7ec, 1.4, [-9.5, 3.2, 5.0]),
    // Right-side crisp platinum rim light strip
    addPanel(5.5, 11, 0xd4e6df, 2.2, [9.2, 1.8, -1.8]),
    // Front-top narrow glossy catchlight bar
    addPanel(9, 1.1, 0xffffff, 3.2, [-1.5, 5.2, 8.2]),
    // Subtle lower bounce strip so bottom bevels read cleanly
    addPanel(10, 4, 0x27272a, 0.85, [0, -7.5, 3.0]),
  ]

  const target = pmrem.fromScene(envScene, 0.035)
  for (const p of parts) {
    p.geo.dispose()
    p.mat.dispose()
  }
  pmrem.dispose()
  return target
}

/**
 * Procedural fine brushed-anodized titanium micro-grain texture (roughness + bump).
 */
function createBrushedMetalTexture(): THREE.CanvasTexture {
  const size = 512
  const canvas = document.createElement('canvas')
  canvas.width = size
  canvas.height = size
  const ctx = canvas.getContext('2d')
  if (ctx) {
    ctx.fillStyle = '#808080'
    ctx.fillRect(0, 0, size, size)
    for (let y = 0; y < size; y++) {
      const lum = 112 + Math.floor((Math.sin(y * 0.73) * 0.5 + 0.5) * 28 + Math.random() * 14)
      ctx.fillStyle = `rgb(${lum},${lum},${lum})`
      ctx.fillRect(0, y, size, 1)
    }
  }
  const tex = new THREE.CanvasTexture(canvas)
  tex.wrapS = THREE.RepeatWrapping
  tex.wrapT = THREE.RepeatWrapping
  tex.repeat.set(2, 2)
  return tex
}

/**
 * Architectural VaultShare Shield silhouette (matches Logo.tsx monogram).
 */
function createShieldPath(scale: number): THREE.Path {
  const s = scale
  const p = new THREE.Path()
  p.moveTo(0, 1.52 * s)
  p.quadraticCurveTo(0.18 * s, 1.52 * s, 0.34 * s, 1.45 * s)
  p.lineTo(1.16 * s, 1.09 * s)
  p.quadraticCurveTo(1.34 * s, 1.01 * s, 1.34 * s, 0.81 * s)
  p.lineTo(1.34 * s, 0.08 * s)
  p.bezierCurveTo(1.34 * s, -0.78 * s, 0.78 * s, -1.36 * s, 0.12 * s, -1.56 * s)
  p.quadraticCurveTo(0, -1.6 * s, -0.12 * s, -1.56 * s)
  p.bezierCurveTo(-0.78 * s, -1.36 * s, -1.34 * s, -0.78 * s, -1.34 * s, 0.08 * s)
  p.lineTo(-1.34 * s, 0.81 * s)
  p.quadraticCurveTo(-1.34 * s, 1.01 * s, -1.16 * s, 1.09 * s)
  p.lineTo(-0.34 * s, 1.45 * s)
  p.quadraticCurveTo(-0.18 * s, 1.52 * s, 0, 1.52 * s)
  p.closePath()
  return p
}

function createShieldShape(scale: number): THREE.Shape {
  const shape = new THREE.Shape()
  const path = createShieldPath(scale)
  shape.curves.push(...path.curves)
  return shape
}

/**
 * Sculpted interlocking "V" Vault Gate chevron matching Logo.tsx.
 */
function createChevronShape(): THREE.Shape {
  const s = new THREE.Shape()
  s.moveTo(-0.62, 0.56)
  s.quadraticCurveTo(-0.7, 0.68, -0.56, 0.72)
  s.quadraticCurveTo(-0.44, 0.74, -0.37, 0.62)
  s.lineTo(0, -0.16)
  s.lineTo(0.37, 0.62)
  s.quadraticCurveTo(0.44, 0.74, 0.56, 0.72)
  s.quadraticCurveTo(0.7, 0.68, 0.62, 0.56)
  s.lineTo(0.14, -0.48)
  s.quadraticCurveTo(0, -0.74, -0.14, -0.48)
  s.closePath()
  return s
}

export default function VaultEmblemScene({ mode, interactive, onError }: Props) {
  const hostRef = useRef<HTMLDivElement>(null)
  const modeRef = useRef<VaultEmblemMode>(mode)
  const interactiveRef = useRef(interactive)

  useEffect(() => {
    modeRef.current = mode
  }, [mode])

  useEffect(() => {
    interactiveRef.current = interactive
  }, [interactive])

  useEffect(() => {
    const host = hostRef.current
    if (!host) return

    let renderer: THREE.WebGLRenderer
    try {
      renderer = new THREE.WebGLRenderer({
        alpha: true,
        antialias: true,
        powerPreference: 'default',
      })
    } catch {
      onError?.()
      return
    }

    const scene = new THREE.Scene()
    const camera = new THREE.PerspectiveCamera(28, 1, 0.1, 45)
    camera.position.set(0, 0.42, 8.6)
    camera.lookAt(0, -0.14, 0)

    renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2))
    renderer.shadowMap.enabled = true
    renderer.shadowMap.type = THREE.PCFSoftShadowMap
    renderer.toneMapping = THREE.ACESFilmicToneMapping
    renderer.toneMappingExposure = 1.15
    renderer.outputColorSpace = THREE.SRGBColorSpace
    renderer.domElement.className = s.canvas
    host.appendChild(renderer.domElement)

    const disposables: { dispose: () => void }[] = []
    const track = <T extends { dispose: () => void }>(item: T): T => {
      disposables.push(item)
      return item
    }

    // Bake crisp studio lightbox reflections + brushed titanium grain
    const envTarget = track(createStudioEnvironment(renderer))
    scene.environment = envTarget.texture
    const brushedTex = track(createBrushedMetalTexture())

    // Calibrated cinema-grade PBR materials
    const shieldMat = track(
      new THREE.MeshPhysicalMaterial({
        color: 0x162124,
        metalness: 0.88,
        roughness: 0.22,
        roughnessMap: brushedTex,
        bumpMap: brushedTex,
        bumpScale: 0.008,
        clearcoat: 0.55,
        clearcoatRoughness: 0.16,
      }),
    )

    const rimChromeMat = track(
      new THREE.MeshPhysicalMaterial({
        color: 0x8ee2cf,
        metalness: 0.94,
        roughness: 0.12,
        clearcoat: 0.9,
        clearcoatRoughness: 0.08,
      }),
    )

    const chevronMat = track(
      new THREE.MeshPhysicalMaterial({
        color: 0x3ec8ab,
        emissive: 0x0b4338,
        emissiveIntensity: 0.32,
        metalness: 0.72,
        roughness: 0.16,
        clearcoat: 0.85,
        clearcoatRoughness: 0.1,
      }),
    )

    const glassMat = track(
      new THREE.MeshPhysicalMaterial({
        color: 0x173733,
        metalness: 0.08,
        roughness: 0.08,
        clearcoat: 1.0,
        clearcoatRoughness: 0.05,
        ior: 1.52,
        iridescence: 0.38,
        iridescenceIOR: 1.35,
        transparent: true,
        opacity: 0.62,
      }),
    )

    const coreOrbMat = track(
      new THREE.MeshPhysicalMaterial({
        color: 0x6af0d4,
        emissive: 0x3ce0be,
        emissiveIntensity: 0.9,
        metalness: 0.25,
        roughness: 0.12,
        clearcoat: 1.0,
      }),
    )

    const ringMat = track(
      new THREE.MeshPhysicalMaterial({
        color: 0xa2d9cc,
        metalness: 0.92,
        roughness: 0.14,
        clearcoat: 0.7,
      }),
    )

    // Master sculptural rig
    const rig = new THREE.Group()
    rig.position.y = 0.22
    scene.add(rig)

    // 1. High-poly CNC-beveled Outer Vault-Shield Housing (matches Logo.tsx)
    const outerShape = createShieldShape(1.0)
    outerShape.holes.push(createShieldPath(0.68))
    const outerGeo = track(
      new THREE.ExtrudeGeometry(outerShape, {
        depth: 0.36,
        bevelEnabled: true,
        bevelThickness: 0.14,
        bevelSize: 0.1,
        bevelSegments: 14,
        curveSegments: 48,
      }),
    )
    outerGeo.center()
    const outerMesh = new THREE.Mesh(outerGeo, shieldMat)
    outerMesh.castShadow = true
    outerMesh.receiveShadow = true
    rig.add(outerMesh)

    // 2. Razor-sharp Machined Inner Chrome-Teal Bezel Collar
    const lipShape = createShieldShape(0.73)
    lipShape.holes.push(createShieldPath(0.65))
    const lipGeo = track(
      new THREE.ExtrudeGeometry(lipShape, {
        depth: 0.44,
        bevelEnabled: true,
        bevelThickness: 0.04,
        bevelSize: 0.03,
        bevelSegments: 8,
        curveSegments: 40,
      }),
    )
    lipGeo.center()
    const lipMesh = new THREE.Mesh(lipGeo, rimChromeMat)
    lipMesh.castShadow = true
    rig.add(lipMesh)

    // 3. Recessed Frosted Optical Crystal Glass Vault Pane
    const glassShape = createShieldShape(0.67)
    const glassGeo = track(
      new THREE.ExtrudeGeometry(glassShape, {
        depth: 0.12,
        bevelEnabled: true,
        bevelThickness: 0.025,
        bevelSize: 0.02,
        bevelSegments: 6,
        curveSegments: 36,
      }),
    )
    glassGeo.center()
    const glassMesh = new THREE.Mesh(glassGeo, glassMat)
    glassMesh.position.z = -0.02
    rig.add(glassMesh)

    // 4. Sculpted 3D Interlocking "V" Vault Gate Chevron
    const chevronShape = createChevronShape()
    const chevronGeo = track(
      new THREE.ExtrudeGeometry(chevronShape, {
        depth: 0.24,
        bevelEnabled: true,
        bevelThickness: 0.065,
        bevelSize: 0.048,
        bevelSegments: 10,
        curveSegments: 32,
      }),
    )
    chevronGeo.center()
    const chevronMesh = new THREE.Mesh(chevronGeo, chevronMat)
    chevronMesh.position.set(0, -0.06, 0.16)
    chevronMesh.castShadow = true
    chevronMesh.receiveShadow = true
    rig.add(chevronMesh)

    // 5. Floating Luminous Cryptographic Key-Core Orb + Inner Precision Halo
    const coreGroup = new THREE.Group()
    coreGroup.position.set(0, 0.46, 0.22)
    rig.add(coreGroup)

    const orbGeo = track(new THREE.SphereGeometry(0.19, 48, 36))
    const orbMesh = new THREE.Mesh(orbGeo, coreOrbMat)
    orbMesh.castShadow = true
    coreGroup.add(orbMesh)

    const haloGeo = track(new THREE.TorusGeometry(0.29, 0.016, 20, 96))
    const haloMesh = new THREE.Mesh(haloGeo, rimChromeMat)
    haloMesh.rotation.x = Math.PI / 2.8
    coreGroup.add(haloMesh)

    // 6. Two Precision Hairline Gyroscopic Encryption Rings (Counter-Rotating)
    const ringOuterGroup = new THREE.Group()
    rig.add(ringOuterGroup)
    const outerRingGeo = track(new THREE.TorusGeometry(1.78, 0.017, 24, 144))
    const outerRingMesh = new THREE.Mesh(outerRingGeo, ringMat)
    outerRingMesh.castShadow = true
    ringOuterGroup.add(outerRingMesh)

    // Two subtle precision index nodes riding the outer ring
    const nodeGeo = track(new THREE.SphereGeometry(0.052, 24, 18))
    const nodeA = new THREE.Mesh(nodeGeo, coreOrbMat)
    nodeA.position.set(1.78, 0, 0)
    ringOuterGroup.add(nodeA)
    const nodeB = new THREE.Mesh(nodeGeo, rimChromeMat)
    nodeB.position.set(-1.78, 0, 0)
    ringOuterGroup.add(nodeB)

    const ringInnerGroup = new THREE.Group()
    rig.add(ringInnerGroup)
    const innerRingGeo = track(new THREE.TorusGeometry(1.56, 0.012, 20, 128))
    const innerRingMesh = new THREE.Mesh(innerRingGeo, rimChromeMat)
    ringInnerGroup.add(innerRingMesh)

    const nodeC = new THREE.Mesh(nodeGeo, coreOrbMat)
    nodeC.scale.setScalar(0.8)
    nodeC.position.set(0, 1.56, 0)
    ringInnerGroup.add(nodeC)

    // 7. Real-Time Ultra-Soft Studio Floor Shadow (2048x2048 shadow map)
    const floorGeo = track(new THREE.PlaneGeometry(18, 18))
    const floorMat = track(
      new THREE.ShadowMaterial({
        color: 0x010405,
        opacity: 0.58,
      }),
    )
    const floor = new THREE.Mesh(floorGeo, floorMat)
    floor.rotation.x = -Math.PI / 2
    floor.position.y = -2.02
    floor.receiveShadow = true
    scene.add(floor)

    // Sculpted three-point studio lights
    const keyLight = new THREE.DirectionalLight(0xffffff, 2.1)
    keyLight.position.set(-1.8, 6.4, 4.2)
    keyLight.castShadow = true
    keyLight.shadow.mapSize.set(2048, 2048)
    keyLight.shadow.camera.near = 1
    keyLight.shadow.camera.far = 18
    keyLight.shadow.camera.left = -3.8
    keyLight.shadow.camera.right = 3.8
    keyLight.shadow.camera.top = 3.8
    keyLight.shadow.camera.bottom = -3.8
    keyLight.shadow.bias = -0.0003
    keyLight.shadow.radius = 6
    scene.add(keyLight)

    const rimLight = new THREE.DirectionalLight(0x4de6c6, 2.4)
    rimLight.position.set(4.6, 2.2, -3.4)
    scene.add(rimLight)

    // Live Dark / Light theme synchronization
    let baseGlow = 0.9
    const applyTheme = (theme: VaultEmblemTheme) => {
      const p = EMBLEM_PALETTES[theme]
      shieldMat.color.setHex(p.shieldMetal)
      shieldMat.roughness = p.shieldRoughness
      shieldMat.metalness = p.shieldMetalness
      rimChromeMat.color.setHex(p.rimChrome)
      chevronMat.color.setHex(p.chevronMetal)
      chevronMat.emissive.setHex(p.chevronEmissive)
      glassMat.color.setHex(p.glassTint)
      coreOrbMat.color.setHex(p.coreOrb)
      coreOrbMat.emissive.setHex(p.coreOrb)
      baseGlow = p.coreEmissiveIntensity
      coreOrbMat.emissiveIntensity = baseGlow
      ringMat.color.setHex(p.ringMetal)
      keyLight.color.setHex(p.keyLight)
      keyLight.intensity = p.keyIntensity
      rimLight.color.setHex(p.rimLight)
      rimLight.intensity = p.rimIntensity
      floorMat.color.setHex(p.shadowColor)
      floorMat.opacity = p.shadowOpacity
      scene.environmentIntensity = p.envIntensity
    }

    applyTheme(resolveEmblemTheme())

    const themeObs = new MutationObserver(() => {
      applyTheme(resolveEmblemTheme())
    })
    themeObs.observe(document.documentElement, {
      attributes: true,
      attributeFilter: ['class', 'data-theme'],
    })

    // Responsive sizing
    const resize = () => {
      const rect = host.getBoundingClientRect()
      const w = Math.max(1, Math.round(rect.width))
      const h = Math.max(1, Math.round(rect.height))
      camera.aspect = w / h
      camera.updateProjectionMatrix()
      renderer.setSize(w, h, false)
    }
    resize()
    const resizeObs = new ResizeObserver(resize)
    resizeObs.observe(host)

    // Smooth pointer parallax + direct click-drag 360° spin with damped inertia
    const pointer = { tx: 0, ty: 0, cx: 0, cy: 0 }
    const drag = { active: false, lastX: 0, lastY: 0, rotY: 0, rotX: 0, curY: 0, curX: 0 }

    const onPointerDown = (e: PointerEvent) => {
      if (!interactiveRef.current) return
      drag.active = true
      drag.lastX = e.clientX
      drag.lastY = e.clientY
      host.setAttribute('data-dragging', 'true')
    }
    const onPointerMove = (e: PointerEvent) => {
      if (!interactiveRef.current) return
      if (drag.active) {
        const dx = e.clientX - drag.lastX
        const dy = e.clientY - drag.lastY
        drag.lastX = e.clientX
        drag.lastY = e.clientY
        drag.rotY += dx * 0.011
        drag.rotX = THREE.MathUtils.clamp(drag.rotX + dy * 0.008, -0.6, 0.6)
        return
      }
      const nx = (e.clientX / Math.max(1, window.innerWidth)) * 2 - 1
      const ny = (e.clientY / Math.max(1, window.innerHeight)) * 2 - 1
      pointer.tx = THREE.MathUtils.clamp(nx, -1, 1)
      pointer.ty = THREE.MathUtils.clamp(ny, -1, 1)
    }
    const onPointerUp = () => {
      if (!drag.active) return
      drag.active = false
      host.removeAttribute('data-dragging')
    }

    host.addEventListener('pointerdown', onPointerDown)
    window.addEventListener('pointermove', onPointerMove, { passive: true })
    window.addEventListener('pointerup', onPointerUp)

    // Off-screen / hidden tab pause
    let visible = true
    let tabVisible = !document.hidden
    let rafId = 0
    let lastTs = performance.now()
    let elapsed = 0
    let ringPhase = 0

    const io = new IntersectionObserver(
      (entries) => {
        visible = entries[0]?.isIntersecting ?? true
      },
      { threshold: 0 },
    )
    io.observe(host)

    const onVisChange = () => {
      tabVisible = !document.hidden
      if (tabVisible) lastTs = performance.now()
    }
    document.addEventListener('visibilitychange', onVisChange)

    const renderFrame = (now: number) => {
      rafId = requestAnimationFrame(renderFrame)
      if (!visible || !tabVisible) {
        lastTs = now
        return
      }

      const dt = Math.min(0.05, Math.max(0.001, (now - lastTs) / 1000))
      lastTs = now
      elapsed += dt

      const m = EMBLEM_MOTION[modeRef.current]
      ringPhase += dt * m.ringSpeed

      pointer.cx += (pointer.tx - pointer.cx) * Math.min(1, dt * 4.5)
      pointer.cy += (pointer.ty - pointer.cy) * Math.min(1, dt * 4.5)
      if (!drag.active) {
        drag.rotY *= Math.pow(0.28, dt)
        drag.rotX *= Math.pow(0.28, dt)
      }
      drag.curY += (drag.rotY - drag.curY) * Math.min(1, dt * 9)
      drag.curX += (drag.rotX - drag.curX) * Math.min(1, dt * 9)

      // Smooth architectural turntable sweep + levitation
      rig.rotation.y = -0.14 + Math.sin(elapsed * 0.62) * m.yawSwing + pointer.cx * 0.28 + drag.curY
      rig.rotation.x = 0.08 + Math.cos(elapsed * 0.48) * m.pitchSwing + pointer.cy * 0.16 + drag.curX
      rig.position.y = 0.22 + Math.sin(elapsed * 1.25) * m.floatAmp

      // Counter-rotating gyroscopic encryption rings
      ringOuterGroup.rotation.x = 1.08 + Math.sin(elapsed * 0.55) * 0.2
      ringOuterGroup.rotation.y = ringPhase * 0.72
      ringOuterGroup.rotation.z = 0.35

      ringInnerGroup.rotation.x = -0.92 + Math.cos(elapsed * 0.48) * 0.18
      ringInnerGroup.rotation.y = -ringPhase * 1.05
      ringInnerGroup.rotation.z = -0.42

      // Floating key-core orb & inner precision halo
      coreGroup.position.y = 0.46 + Math.sin(elapsed * 1.8) * 0.04
      haloMesh.rotation.z = ringPhase * 1.6
      haloMesh.rotation.x = Math.PI / 2.8 + Math.sin(elapsed * 1.1) * 0.24

      // Subtle cryptographic core glow breath
      const pulse = (Math.sin(elapsed * m.pulseFreq) * 0.5 + 0.5) * m.pulseBoost
      coreOrbMat.emissiveIntensity = baseGlow + pulse

      renderer.render(scene, camera)
    }

    rafId = requestAnimationFrame(renderFrame)

    return () => {
      cancelAnimationFrame(rafId)
      host.removeEventListener('pointerdown', onPointerDown)
      window.removeEventListener('pointermove', onPointerMove)
      window.removeEventListener('pointerup', onPointerUp)
      document.removeEventListener('visibilitychange', onVisChange)
      io.disconnect()
      resizeObs.disconnect()
      themeObs.disconnect()

      for (const item of disposables) {
        item.dispose()
      }
      renderer.dispose()
      renderer.domElement.remove()
    }
  }, [onError])

  return <div ref={hostRef} className={s.canvasHost} />
}
