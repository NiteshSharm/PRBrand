export function downloadTextFile(
  text: string,
  fileName: string,
  contentType = 'text/plain;charset=utf-8',
) {
  const url = URL.createObjectURL(new Blob([text], { type: contentType }))
  const link = document.createElement('a')
  link.href = url
  link.download = fileName.replace(/[<>:"/\\|?*\u0000-\u001f]/g, '_') || 'download.txt'
  document.body.append(link)
  link.click()
  link.remove()
  window.setTimeout(() => URL.revokeObjectURL(url), 0)
}
