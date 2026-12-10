// Set GITHUB_PAGES=1 when building for https://bolorundurowb.github.io/ArcSharp/
const basePath = process.env.GITHUB_PAGES ? '/ArcSharp' : ''

/** @type {import('next').NextConfig} */
const nextConfig = {
  output: 'export',
  trailingSlash: true,
  basePath,
  images: { unoptimized: true },
  env: { NEXT_PUBLIC_BASE_PATH: basePath },
}

export default nextConfig
