import { Button, ErrorState } from '@/components'
import { StepCard } from '@/layouts/StepCard/StepCard'
import { useDocumentTitle } from '@/hooks/useCrumbs'
import { useSession } from '@/store/session'

export default function NotFoundPage() {
  useDocumentTitle('Not found')
  // signed-out visitors used to be sent to /vaults and bounced through /signin; give them home instead
  const signedIn = useSession((st) => st.user !== null)

  return (
    <StepCard width={720}>
      <ErrorState
        code="404"
        title="This address doesn't exist"
        actions={
          signedIn ? (
            <Button to="/vaults" variant="ghost">
              Go to your vaults
            </Button>
          ) : (
            <>
              <Button to="/" variant="ghost">
                Back to the start
              </Button>
              <Button to="/signin" variant="ghost">
                Sign in
              </Button>
            </>
          )
        }
      >
        The link may be mistyped or old. Nothing was denied to you: there is simply no page here. If
        someone shared it with you, ask them to send it again.
      </ErrorState>
    </StepCard>
  )
}
