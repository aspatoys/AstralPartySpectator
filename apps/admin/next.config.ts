import type { NextConfig } from "next";

const apiProxyTarget = (process.env.API_PROXY_TARGET ?? "http://localhost:5164").replace(/\/+$/, "");
const isStaticExport = process.env.NEXT_STATIC_EXPORT === "1";

const nextConfig: NextConfig = {
  output: isStaticExport ? "export" : "standalone",
  trailingSlash: isStaticExport,
  images: isStaticExport ? { unoptimized: true } : undefined,
  poweredByHeader: false,
  turbopack: {
    rules: {
      "*.css": {
        loaders: ["@tailwindcss/turbopack"],
        as: "*.css",
      },
    },
  },
  ...(isStaticExport
    ? {}
    : {
        async rewrites() {
          return [
            { source: "/api/:path*", destination: `${apiProxyTarget}/api/:path*` },
            { source: "/health", destination: `${apiProxyTarget}/health` },
            { source: "/openapi/:path*", destination: `${apiProxyTarget}/openapi/:path*` },
            { source: "/scalar/:path*", destination: `${apiProxyTarget}/scalar/:path*` },
          ];
        },
        async headers() {
          return [
            {
              source: "/:path*",
              headers: [
                { key: "X-Robots-Tag", value: "noindex, nofollow" },
                { key: "X-Accel-Buffering", value: "no" },
              ],
            },
          ];
        },
      }),
};

export default nextConfig;
