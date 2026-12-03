import { toast } from 'sonner'
import { errorMessage } from '@/lib/errorMessage'

/** A failed call as an error toast: the API's own message when it sent one, the fallback for anything else. */
export const toastError = (error: unknown, fallback: string) => toast.error(errorMessage(error, fallback))
