import {demoActivityCount, type DemoCourse} from './demoData'

export default function DemoCourseCard({course, onOpen}: {course: DemoCourse; onOpen: (id: number) => void}) {
  return (
    <button className={`demo-course-card demo-accent-${course.accent}`} onClick={() => onOpen(course.id)}>
      <img className="demo-course-cover" src={course.image} alt="" />
      <span className="demo-course-card-content">
        <span className="demo-pill">{course.subject}</span>
        <strong>{course.title}</strong>
        <span className="demo-course-instructor">Taught by {course.instructor}</span>
        <span className="demo-course-summary">{course.summary}</span>
        <span className="demo-course-meta">{course.sections.length} {course.sections.length === 1 ? 'section' : 'sections'} · {demoActivityCount(course)} activities <span aria-hidden="true">→</span></span>
      </span>
    </button>
  )
}
