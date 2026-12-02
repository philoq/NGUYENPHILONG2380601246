import Cookies from 'js-cookie'
export const ADMIN_TOKEN = 'tp_admin_token'
export const getToken = () => Cookies.get(ADMIN_TOKEN) || ''
export const saveToken = (token: string) => Cookies.set(ADMIN_TOKEN, token, { expires: 1, sameSite: 'strict', secure: window.location.protocol === 'https:' })
export const clearAuth = () => Cookies.remove(ADMIN_TOKEN)
