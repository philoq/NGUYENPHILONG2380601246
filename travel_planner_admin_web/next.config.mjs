import nextConstants from 'next/constants.js'

const { PHASE_DEVELOPMENT_SERVER } = nextConstants

/** @type {(phase: string) => import('next').NextConfig} */
export default function config(phase) {
  const defaultDir = phase === PHASE_DEVELOPMENT_SERVER ? '.next-dev' : '.next'
  return { distDir: process.env.NEXT_BUILD_DIR || defaultDir }
}
