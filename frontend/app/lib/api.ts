import type { Client } from 'openapi-fetch'
import type { paths } from '@/lib/types'
import createClient from 'openapi-fetch'

let apiClient: Client<paths> | null = null

export const getApiClient = (): Client<paths> => {
  if (apiClient === null) {
    const config = useRuntimeConfig()
    apiClient = createClient<paths>({
      baseUrl: config.public.apiBaseUrl,
    })
  }
  return apiClient
}
