# Development object-storage images

MinIO's former Docker Hub repositories are unavailable. Authenticated anonymous pulls of the previously pinned Quay manifests also failed when checked on 2026-10-26. This Dockerfile builds upstream source without depending on either vendor image repository. Both Compose and infrastructure tests use the resulting local image.

| Component | Upstream release | Immutable source commit | SHA-256 of downloaded source archive |
|---|---|---|---|
| Server | RELEASE.2025-10-15T17-29-55Z | `9e49d5e7a648f00e26f2246f4dc28e6b07f8c84a` | `45521908307306e925c98d629e1c17d78c8b72b6ee242b1bfb1409f7d8ee5841` |
| Client | RELEASE.2025-08-13T08-35-41Z | `7394ce0dd2a80935aded936b09fa12cbb3cb8096` | `95cd293c7119f16921a6dc515a1fb74a2227f19fd994b9c8b770a154e802ac44` |

The source archives were downloaded from upstream GitHub codeload and their hashes verified locally. Both exact sources successfully cross-compiled to Linux/amd64 ELF binaries with Go 1.27.3, CGO disabled, and the Dockerfile's build flags. BuildKit verifies the same archive digests before extraction. Go modules remain pinned by upstream `go.mod`/`go.sum`, with checksum verification enabled and module edits prohibited during the build. CI caches BuildKit layers through the GitHub Actions cache. The initial build needs network access and can take several minutes. Cross-compilation does not establish that the containers started or the S3 acceptance tests passed.

Build only the test server from the backend directory:

```powershell
docker build --target minio -t vaultshare-minio:source-9e49d5e7 docker/storage
```

Tests use this local image with image pulling disabled. `VAULTSHARE_MINIO_IMAGE` can select another locally built compatible image. Compose builds both targets automatically. The new source release does not guarantee all functions of older MinIO console versions; initialization uses `mc`, not console administration.

This is external development/test infrastructure, not a new VaultShare backend framework. Production should use an actively maintained S3 service with versioning and the required CORS/authorization controls. Upstream MinIO server development is archived; pinning and compiling its final published source does not establish that its dependencies are vulnerability-free. Container/Go dependency scanning and real Docker execution remain separate verification steps. Included upstream sources retain their AGPL license; image labels and bundled license files identify them.

Upstream: [server release](https://github.com/minio/minio/releases/tag/RELEASE.2025-10-15T17-29-55Z), [client release](https://github.com/minio/mc/releases/tag/RELEASE.2025-08-13T08-35-41Z).
