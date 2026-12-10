// The approved Backend parser recognizes Markdown and CSV extensions only.
// Size ceilings and content validation are authoritative on the server.
export const documentAccept = '.md,.markdown,.csv'

export function documentAttachmentIssue(files: readonly Pick<File, 'name' | 'size'>[]): string | null {
  if (files.length !== 1) return 'فقط یک سند در هر درخواست انتخاب کنید.'
  if (!/\.(md|markdown|csv)$/i.test(files[0].name)) return 'فرمت سند پشتیبانی نمی‌شود؛ فایل Markdown یا CSV انتخاب کنید.'
  if (files[0].size === 0) return 'فایل خالی برای تحلیل قابل پذیرش نیست.'
  return null
}
