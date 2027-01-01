// Decode large backups off the UI thread. Only a yes/no answer returns to the page.
self.onmessage = async ({ data: file }: MessageEvent<Blob>) => {
  try {
    const value = JSON.parse(await file.text())
    self.postMessage(value?.version === 1 && typeof value.sha256 === 'string' &&
      /^[a-f0-9]{64}$/i.test(value.sha256) && typeof value.data?.course?.title === 'string' &&
      Array.isArray(value.data.conversations) && Array.isArray(value.data.words) &&
      Array.isArray(value.data.reviewLogs))
  } catch {
    self.postMessage(false)
  }
}
