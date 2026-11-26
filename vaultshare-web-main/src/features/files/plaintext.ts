import { useQuery } from '@tanstack/react-query'
import type { VersionDto } from '@/api/types'
import { fromBase64, toHex } from '@/crypto'
import { formatBytes } from '@/utils/format'
import { decryptVersion } from './download'

// the commit-time digest is over ciphertext, so it's fine to show it anywhere
export const digestHex = (b64: string) => toHex(fromBase64(b64))

// clean human-readable file size on the second line of a file row
export function cipherMeta(v: Pick<VersionDto, 'digest' | 'sizeBytes'>) {
  return formatBytes(v.sizeBytes)
}

/*
  Decrypted bytes of one version, for previews. They live in react-query's
  memory only: dropped a minute after the page stops using them, and all at
  once when the vault locks (see keys.ts). Nothing goes to disk or storage.
*/
export function usePlaintext(fileId: string | undefined, versionId: string | undefined) {
  return useQuery({
    queryKey: ['plaintext', versionId],
    queryFn: ({ signal }) => decryptVersion(fileId!, versionId!, undefined, signal),
    enabled: Boolean(fileId && versionId),
    staleTime: Infinity,
    gcTime: 60_000,
    retry: false,
  })
}

const TEXT_TYPES = new Set([
  'application/json',
  'application/xml',
  'application/javascript',
  'application/x-javascript',
  'application/typescript',
  'application/x-yaml',
  'application/yaml',
  'application/sql',
  'application/x-sh',
  'application/xhtml+xml',
  'text/markdown',
  'text/csv',
  'text/tab-separated-values',
  'image/svg+xml',
])

const TEXT_EXTS = new Set([
  'txt',
  'md',
  'markdown',
  'csv',
  'tsv',
  'json',
  'xml',
  'html',
  'htm',
  'css',
  'scss',
  'js',
  'jsx',
  'mjs',
  'cjs',
  'ts',
  'tsx',
  'py',
  'cs',
  'java',
  'c',
  'cpp',
  'h',
  'hpp',
  'go',
  'rs',
  'php',
  'rb',
  'sh',
  'bash',
  'ps1',
  'bat',
  'cmd',
  'sql',
  'yml',
  'yaml',
  'toml',
  'ini',
  'env',
  'log',
  'cfg',
  'conf',
])

export function fileExt(name = '') {
  const dot = name.lastIndexOf('.')
  return dot > 0 ? name.slice(dot + 1).toLowerCase() : ''
}

export function isTextLike(mimeType: string, name = '') {
  const clean = mimeType.split(';')[0].trim().toLowerCase()
  return clean.startsWith('text/') || TEXT_TYPES.has(clean) || TEXT_EXTS.has(fileExt(name))
}

// Every file type has a preview experience (inline viewer for media/docs/text/zip, or inspector card)
export function canPreview(_mimeType?: string) {
  void _mimeType
  return true
}
