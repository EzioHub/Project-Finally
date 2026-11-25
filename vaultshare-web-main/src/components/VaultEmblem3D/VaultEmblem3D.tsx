import { Component, Suspense, lazy, useCallback, useEffect, useState, type ReactNode } from 'react'
import { hasWebGLSupport, type VaultEmblemMode, type VaultEmblemSize } from './config'
import { VaultEmblemFallback } from './VaultEmblemFallback'
import s from './VaultEmblem3D.module.css'

const LazyScene = lazy(() => import('./VaultEmblemScene'))

export interface VaultEmblem3DProps {
  mode?: VaultEmblemMode
  size?: VaultEmblemSize
  interactive?: boolean
  className?: string
  label?: string
}

class SceneErrorBoundary extends Component<
  { fallback: ReactNode; children: ReactNode },
  { failed: boolean }
> {
  state = { failed: false }

  static getDerivedStateFromError() {
    return { failed: true }
  }

  render() {
    if (this.state.failed) return this.props.fallback
    return this.props.children
  }
}

export function VaultEmblem3D({
  mode = 'idle',
  size = 'lg',
  interactive = true,
  className = '',
  label,
}: VaultEmblem3DProps) {
  const [canRender3D, setCanRender3D] = useState(false)

  useEffect(() => {
    setCanRender3D(hasWebGLSupport())
  }, [])

  const handleSceneError = useCallback(() => {
    setCanRender3D(false)
  }, [])

  const fallback = <VaultEmblemFallback mode={mode} />

  return (
    <div
      className={`${s.stage} ${s[size]} ${interactive ? s.interactive : ''} ${className}`}
      aria-hidden={!label}
      role={label ? 'img' : undefined}
      aria-label={label}
      data-vault-3d={canRender3D ? 'webgl' : 'fallback'}
      data-vault-mode={mode}
      title={interactive ? 'Drag to rotate 3D vault' : undefined}
    >
      {canRender3D ? (
        <SceneErrorBoundary fallback={fallback}>
          <Suspense fallback={fallback}>
            <LazyScene mode={mode} interactive={interactive} onError={handleSceneError} />
          </Suspense>
        </SceneErrorBoundary>
      ) : (
        fallback
      )}
    </div>
  )
}
