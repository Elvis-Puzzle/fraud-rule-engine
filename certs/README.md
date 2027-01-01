# certs/

Optional, **git-ignored** folder for extra root CA certificates.

If your network routes HTTPS through a TLS-inspecting proxy, `dotnet restore` inside the Docker
build fails with a certificate-chain error. Drop your proxy's root CA here as `*.pem` and
`docker build` will trust it (see the first stage of the `Dockerfile`). On an ordinary network
leave this folder empty — the build works as is.

Certificates placed here are ignored by git on purpose, so no organisation's certificate is ever
published with this repository.
