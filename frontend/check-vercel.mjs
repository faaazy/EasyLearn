// Both variables are optional for local demos, but mandatory on the public site.
const { VITE_SUPABASE_URL: url, VITE_SUPABASE_PUBLISHABLE_KEY: key } = process.env
if (!/^https:\/\/[a-z0-9-]+\.supabase\.co$/.test(url ?? '') ||
    !/^sb_publishable_[a-zA-Z0-9_-]+$/.test(key ?? '')) {
  console.error('Set VITE_SUPABASE_URL and VITE_SUPABASE_PUBLISHABLE_KEY in Vercel before building.')
  process.exit(1)
}
