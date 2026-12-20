import type { Client } from 'openapi-fetch'
import type { paths } from '@/lib/types'
import createClient from 'openapi-fetch'
import { readAuthToken } from '@/lib/auth-storage'

let apiClient: Client<paths> | null = null

export const getApiClient = (): Client<paths> => {
  if (apiClient === null) {
    const config = useRuntimeConfig()
    apiClient = createClient<paths>({
      baseUrl: config.public.apiBaseUrl,
    })
    apiClient.use({
      onRequest: ({ request }): Request => {
        const token = readAuthToken()
        if (token !== null && !request.headers.has('Authorization')) {
          request.headers.set('Authorization', `Bearer ${token}`)
        }
        return request
      },
    })
  }
  return apiClient
}
