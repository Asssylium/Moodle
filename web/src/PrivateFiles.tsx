import {useEffect, useState} from 'react'

type PrivateFile = {id: string; fileName: string; areaPath: string; fileSize: number; createdAt: string}

export default function PrivateFiles({token}: {token: string}) {
  const [files, setFiles] = useState<PrivateFile[]>([])
  const [error, setError] = useState('')

  useEffect(() => {
    let active = true
    fetch('/api/lms/private-files', {headers: {Authorization: `Bearer ${token}`}})
      .then(async response => {
        if (!response.ok) throw new Error(`Unable to load private files (${response.status}).`)
        return response.json() as Promise<PrivateFile[]>
      })
      .then(nextFiles => {if (active) setFiles(nextFiles)})
      .catch(reason => {
        if (active) setError(reason instanceof Error ? reason.message : 'Unable to load private files.')
      })
    return () => {active = false}
  }, [token])

  async function download(file: PrivateFile) {
    try {
      const response = await fetch(`/api/lms/files/${file.id}`, {
        headers: {Authorization: `Bearer ${token}`},
      })
      if (!response.ok) throw new Error(`Download failed (${response.status}).`)
      const objectUrl = URL.createObjectURL(await response.blob())
      const anchor = document.createElement('a')
      anchor.href = objectUrl
      anchor.download = file.fileName
      anchor.click()
      URL.revokeObjectURL(objectUrl)
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : 'Unable to download private file.')
    }
  }

  return <section className="panel">
    <h2>My private files <span className="count">{files.length}</span></h2>
    {error && <p className="notice" role="status">{error}</p>}
    {files.length ? <ul>{files.map(file => <li key={file.id}>
      <button type="button" className="link-button" onClick={() => void download(file)}>
        {`${file.areaPath}${file.fileName}`} ({Math.ceil(file.fileSize / 1024)} KB)
      </button>
    </li>)}</ul> : <p>No imported private files.</p>}
  </section>
}
