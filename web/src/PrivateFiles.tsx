import {ActionButton, Panel} from './ui'
import {useEffect, useState} from 'react'
import {Alert, Avatar, Box, List, ListItem, Typography} from '@mui/material'
import InsertDriveFileOutlinedIcon from '@mui/icons-material/InsertDriveFileOutlined'
import DownloadOutlinedIcon from '@mui/icons-material/DownloadOutlined'

type PrivateFile = {id: string; fileName: string; areaPath: string; fileSize: number; createdAt: string}

export default function PrivateFiles({token}: {token: string}) {
  const [files, setFiles] = useState<PrivateFile[]>([])
  const [error, setError] = useState('')

  useEffect(() => {
    let active = true
    fetch('/api/lms/private-files', {headers: {Authorization: `Bearer ${token}`}})
      .then(async (response) => {
        if (!response.ok) throw new Error(`Unable to load private files (${response.status}).`)
        return response.json() as Promise<PrivateFile[]>
      })
      .then((nextFiles) => {
        if (active) setFiles(nextFiles)
      })
      .catch((reason) => {
        if (active) setError(reason instanceof Error ? reason.message : 'Unable to load private files.')
      })
    return () => {
      active = false
    }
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

  return (
    <Panel className="panel">
      {error && <Alert severity="error">{error}</Alert>}
      {files.length ? (
        <List disablePadding>
          {files.map((file, index) => (
            <ListItem
              key={file.id}
              disableGutters
              divider={index < files.length - 1}
              sx={{gap: 1.5, py: 1.5, flexWrap: 'wrap'}}
            >
              <Avatar variant="rounded" sx={{bgcolor: 'primary.light', color: 'primary.dark'}}>
                <InsertDriveFileOutlinedIcon fontSize="small" />
              </Avatar>
              <Box sx={{minWidth: 0, flex: '1 1 140px'}}>
                <Typography fontWeight={700}>{file.fileName}</Typography>
                <Typography variant="body2" color="text.secondary">
                  {file.areaPath} · {Math.ceil(file.fileSize / 1024)} KB
                </Typography>
              </Box>
              <ActionButton
                type="button"
                startIcon={<DownloadOutlinedIcon />}
                aria-label={`Download ${file.fileName}`}
                onClick={() => void download(file)}
              >
                Download
              </ActionButton>
            </ListItem>
          ))}
        </List>
      ) : (
        <Typography color="text.secondary">No imported private files.</Typography>
      )}
    </Panel>
  )
}
