import axios from 'axios'
import { getToken, clearAuth } from './auth'

export const BASE_URL = process.env.NEXT_PUBLIC_API_URL || 'http://localhost:5004/api'
const axiosClient = axios.create({ baseURL: BASE_URL, timeout: 30000 })
axiosClient.interceptors.request.use(config => {
  const token = getToken()
  if (token) config.headers.Authorization = `Bearer ${token}`
  return config
})
axiosClient.interceptors.response.use(response => response.data, error => {
  if (error.response?.status === 401 && !error.config?.url?.toLowerCase().includes('/users/login')) {
    clearAuth()
    if (typeof window !== 'undefined') window.location.assign('/login')
  }
  return Promise.reject(new Error(error.response?.data?.message || (error.response?.status === 403 ? 'Tài khoản chưa được cấp quyền quản trị.' : error.message || 'Không kết nối được API.')))
})
export default axiosClient
declare module 'axios' {
  interface AxiosInstance {
    get<T = any>(url: string, config?: import('axios').AxiosRequestConfig): Promise<T>
    post<T = any>(url: string, data?: any, config?: import('axios').AxiosRequestConfig): Promise<T>
    put<T = any>(url: string, data?: any, config?: import('axios').AxiosRequestConfig): Promise<T>
  }
}
