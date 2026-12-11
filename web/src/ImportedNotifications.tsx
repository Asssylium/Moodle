import {ActionButton, Panel} from './ui'
import {useEffect, useState} from 'react'
import {Alert, Avatar, Box, Chip, List, ListItem, Stack, Typography} from '@mui/material'
import NotificationsNoneOutlinedIcon from '@mui/icons-material/NotificationsNoneOutlined'

type MoodleNotification = {
  sourceKey: string
  notificationId: number
  senderName: string | null
  subject: string
  body: string
  component: string
  eventType: string
  contextUrlName: string
  sentAt: string
  readAt: string | null
}

export default function ImportedNotifications({token}: {token: string}) {
  const [notifications, setNotifications] = useState<MoodleNotification[]>([])
  const [error, setError] = useState('')
  const unreadCount = notifications.filter((notification) => !notification.readAt).length

  useEffect(() => {
    let active = true
    fetch('/api/lms/moodle-history/notifications', {headers: {Authorization: `Bearer ${token}`}})
      .then(async (response) => {
        if (!response.ok) throw new Error(`Unable to load imported notifications (${response.status}).`)
        return response.json() as Promise<MoodleNotification[]>
      })
      .then((nextNotifications) => {
        if (active) setNotifications(nextNotifications)
      })
      .catch((reason) => {
        if (active) setError(reason instanceof Error ? reason.message : 'Unable to load imported notifications.')
      })
    return () => {
      active = false
    }
  }, [token])

  async function markRead(notification: MoodleNotification) {
    try {
      const response = await fetch(
        `/api/lms/moodle-history/notifications/${notification.sourceKey}/${notification.notificationId}/read`,
        {method: 'PUT', headers: {Authorization: `Bearer ${token}`}},
      )
      if (!response.ok) throw new Error(`Unable to mark notification read (${response.status}).`)
      setNotifications((current) =>
        current.map((item) =>
          item.sourceKey === notification.sourceKey && item.notificationId === notification.notificationId
            ? {...item, readAt: new Date().toISOString()}
            : item,
        ),
      )
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : 'Unable to mark notification read.')
    }
  }

  return (
    <Panel className="panel">
      <Stack direction="row" justifyContent="space-between" alignItems="baseline" gap={1} flexWrap="wrap">
        <Typography component="h2" variant="h6">
          Inbox
        </Typography>
        <Chip
          label={`${unreadCount} unread`}
          color={unreadCount ? 'primary' : 'default'}
          size="small"
          variant="outlined"
        />
      </Stack>
      {error && <Alert severity="error">{error}</Alert>}
      {notifications.length ? (
        <List disablePadding>
          {notifications.map((notification, index) => (
            <ListItem
              key={`${notification.sourceKey}:${notification.notificationId}`}
              disableGutters
              divider={index < notifications.length - 1}
              alignItems="flex-start"
              sx={{gap: 1.5, py: 2}}
            >
              <Avatar
                variant="rounded"
                sx={{bgcolor: notification.readAt ? 'action.hover' : 'primary.light', color: 'primary.dark'}}
              >
                <NotificationsNoneOutlinedIcon fontSize="small" />
              </Avatar>
              <Box sx={{minWidth: 0, flex: 1}}>
                <Typography fontWeight={notification.readAt ? 500 : 700}>
                  {notification.subject || notification.eventType}
                </Typography>
                <Typography variant="body2" color="text.secondary" sx={{mt: 0.5}}>
                  {notification.body}
                </Typography>
                <Typography variant="caption" color="text.secondary" sx={{display: 'block', mt: 0.75}}>
                  {[
                    notification.contextUrlName,
                    notification.senderName ?? 'Moodle system',
                    new Date(notification.sentAt).toLocaleString(),
                  ]
                    .filter(Boolean)
                    .join(' · ')}
                </Typography>
                {!notification.readAt && (
                  <ActionButton
                    type="button"
                    className="link-button"
                    sx={{mt: 0.5}}
                    onClick={() => void markRead(notification)}
                  >
                    Mark as read
                  </ActionButton>
                )}
              </Box>
            </ListItem>
          ))}
        </List>
      ) : (
        <Typography color="text.secondary">No imported notifications.</Typography>
      )}
    </Panel>
  )
}
