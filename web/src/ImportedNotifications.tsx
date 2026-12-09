import {useEffect, useState} from 'react'

type MoodleNotification = {
  sourceKey: string; notificationId: number; senderName: string | null; subject: string; body: string
  component: string; eventType: string; contextUrlName: string; sentAt: string; readAt: string | null
}

export default function ImportedNotifications({token}: {token: string}) {
  const [notifications, setNotifications] = useState<MoodleNotification[]>([])
  const [error, setError] = useState('')
  const unreadCount = notifications.filter(notification => !notification.readAt).length

  useEffect(() => {
    let active = true
    fetch('/api/lms/moodle-history/notifications', {headers: {Authorization: `Bearer ${token}`}})
      .then(async response => {
        if (!response.ok) throw new Error(`Unable to load imported notifications (${response.status}).`)
        return response.json() as Promise<MoodleNotification[]>
      })
      .then(nextNotifications => {if (active) setNotifications(nextNotifications)})
      .catch(reason => {
        if (active) setError(reason instanceof Error ? reason.message : 'Unable to load imported notifications.')
      })
    return () => {active = false}
  }, [token])

  async function markRead(notification: MoodleNotification) {
    try {
      const response = await fetch(
        `/api/lms/moodle-history/notifications/${notification.sourceKey}/${notification.notificationId}/read`,
        {method: 'PUT', headers: {Authorization: `Bearer ${token}`}},
      )
      if (!response.ok) throw new Error(`Unable to mark notification read (${response.status}).`)
      setNotifications(current => current.map(item => item.sourceKey === notification.sourceKey &&
        item.notificationId === notification.notificationId
        ? {...item, readAt: new Date().toISOString()} : item))
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : 'Unable to mark notification read.')
    }
  }

  return <section className="panel">
    <h2>Imported notifications <span className="count">{unreadCount} unread</span></h2>
    {error && <p className="notice" role="status">{error}</p>}
    {notifications.length ? <ul className="message-list">{notifications.map(notification =>
      <li key={`${notification.sourceKey}:${notification.notificationId}`}>
        <strong>{notification.subject || notification.eventType}</strong>
        <p>{notification.body}</p>
        {notification.contextUrlName && <small>{notification.contextUrlName} · </small>}
        <small>{notification.senderName ?? 'Moodle system'} · {notification.component} · {
          notification.readAt ? 'Read' : 'Unread'} · {new Date(notification.sentAt).toLocaleString()}</small>
        {!notification.readAt && <button type="button" onClick={() => void markRead(notification)}>
          Mark as read
        </button>}
      </li>)}</ul> : <p>No imported notifications.</p>}
  </section>
}
