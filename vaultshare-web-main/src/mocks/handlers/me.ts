import { delay, http, HttpResponse } from 'msw'
import type { UserDto, UserLookupDto } from '@/api/types'
import { db, save, type MockUser } from '../db'
import { API, authenticate, problem } from './utils'

export function toUserDto(u: MockUser): UserDto {
  return {
    id: u.id,
    email: u.email,
    displayName: u.displayName,
    avatarUrl: u.avatarUrl,
    locale: u.locale,
    status: u.status,
    systemRole: u.systemRole,
    keyVersion: u.keyVersion,
    mfaEnabled: db.factors.some((f) => f.userId === u.id && f.confirmed),
    idleLockMinutes: u.idleLockMinutes,
    createdAt: u.createdAt,
  }
}

export const meHandlers = [
  http.get(`${API}/me`, async ({ request }) => {
    await delay()
    const auth = authenticate(request, { onboarding: true })
    if (auth.error) return auth.error
    return HttpResponse.json(toUserDto(auth.user))
  }),

  http.patch(`${API}/me`, async ({ request }) => {
    await delay()
    const auth = authenticate(request)
    if (auth.error) return auth.error
    const user = auth.user

    const body = (await request.json()) as { displayName?: string; locale?: string }
    if (body.displayName !== undefined) {
      const name = body.displayName.trim()
      if (name.length < 2 || name.length > 80) {
        return problem(400, 'VALIDATION_FAILED', 'Check the highlighted fields.', {
          errors: { displayName: ['Use between 2 and 80 characters.'] },
        })
      }
      user.displayName = name
    }
    if (body.locale) user.locale = body.locale
    save()
    return HttpResponse.json(toUserDto(user))
  }),

  http.put(`${API}/me/avatar`, async ({ request }) => {
    const auth = authenticate(request)
    if (auth.error) return auth.error
    const file = (await request.formData()).get('file')
    if (!(file instanceof File) || !['image/png', 'image/jpeg'].includes(file.type) || file.size > 1_000_000) {
      return problem(400, 'VALIDATION_FAILED', 'Choose a PNG or JPEG no larger than 1,000,000 bytes.')
    }
    try {
      const image = await createImageBitmap(file)
      const scale = Math.min(1, 512 / Math.max(image.width, image.height))
      const canvas = new OffscreenCanvas(Math.max(1, Math.round(image.width * scale)), Math.max(1, Math.round(image.height * scale)))
      canvas.getContext('2d')!.drawImage(image, 0, 0, canvas.width, canvas.height)
      image.close()
      const clean = await canvas.convertToBlob({ type: 'image/png' })
      auth.user.avatarUrl = await new Promise<string>((resolve, reject) => {
        const reader = new FileReader()
        reader.onload = () => resolve(String(reader.result))
        reader.onerror = () => reject(reader.error)
        reader.readAsDataURL(clean)
      })
      save()
      return HttpResponse.json({ avatarUrl: auth.user.avatarUrl })
    } catch {
      return problem(400, 'VALIDATION_FAILED', 'That image could not be decoded.')
    }
  }),

  // exact email only, so it can't be used to list who has an account
  http.get(`${API}/users/lookup`, async ({ request }) => {
    await delay()
    const auth = authenticate(request)
    if (auth.error) return auth.error

    const email = new URL(request.url).searchParams.get('email')?.trim().toLowerCase() ?? ''
    const u = db.users.find((x) => x.email.toLowerCase() === email && x.status === 'active')
    if (!u || !u.publicKey)
      return problem(404, 'USER_NOT_FOUND', 'No VaultShare account uses this email.')

    const found: UserLookupDto = {
      userId: u.id,
      email: u.email,
      displayName: u.displayName,
      publicKey: u.publicKey,
      keyVersion: u.keyVersion,
      fingerprint: u.fingerprint,
    }
    return HttpResponse.json(found)
  }),
]
