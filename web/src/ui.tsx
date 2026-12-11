import {useId, type ComponentProps, type ReactNode} from 'react'
import {
  Accordion,
  AccordionDetails,
  AccordionSummary,
  Button,
  Checkbox,
  NativeSelect,
  OutlinedInput,
  Paper,
  Radio,
  type ButtonProps,
} from '@mui/material'
import ExpandMoreRoundedIcon from '@mui/icons-material/ExpandMoreRounded'

export function ActionButton({type = 'submit', className, ...props}: ButtonProps) {
  const isText = className === 'link-button' || className?.startsWith('provider')

  return (
    <Button
      {...props}
      type={type}
      className={className}
      variant={isText ? 'text' : type === 'submit' || className === 'primary-button' ? 'contained' : 'outlined'}
    />
  )
}

export function FieldInput({
  type,
  id,
  value,
  defaultValue,
  disabled,
  required,
  onChange,
  checked,
  ...inputProps
}: ComponentProps<'input'>) {
  if (type === 'checkbox' || type === 'radio') {
    const Control = type === 'checkbox' ? Checkbox : Radio
    return (
      <Control
        size="small"
        checked={checked}
        value={value}
        disabled={disabled}
        required={required}
        onChange={onChange}
        slotProps={{input: {...inputProps, id, defaultValue}}}
      />
    )
  }

  return (
    <OutlinedInput
      id={id}
      type={type}
      value={value}
      defaultValue={defaultValue}
      disabled={disabled}
      required={required}
      onChange={onChange}
      fullWidth
      size="small"
      slotProps={{input: inputProps}}
    />
  )
}

export function FieldTextarea({
  id,
  value,
  defaultValue,
  disabled,
  required,
  onChange,
  rows,
  ...inputProps
}: ComponentProps<'textarea'>) {
  return (
    <OutlinedInput
      id={id}
      value={value}
      defaultValue={defaultValue}
      disabled={disabled}
      required={required}
      onChange={onChange as ComponentProps<typeof OutlinedInput>['onChange']}
      multiline
      rows={rows}
      minRows={rows ? undefined : 3}
      fullWidth
      size="small"
      inputProps={inputProps}
    />
  )
}

export function FieldSelect({
  id,
  value,
  defaultValue,
  disabled,
  required,
  onChange,
  children,
  ...inputProps
}: ComponentProps<'select'>) {
  return (
    <NativeSelect
      value={value}
      defaultValue={defaultValue}
      disabled={disabled}
      onChange={onChange}
      input={<OutlinedInput fullWidth required={required} size="small" />}
      inputProps={{...inputProps, id, required}}
    >
      {children}
    </NativeSelect>
  )
}

export function Panel({children, className = 'panel', ...props}: ComponentProps<'section'>) {
  return (
    <Paper component="section" variant="outlined" className={className} {...props}>
      {children}
    </Paper>
  )
}

export function Disclosure({label, children, className, mountOnEnter}: {
  label: ReactNode
  children: ReactNode
  className?: string
  mountOnEnter?: boolean
}) {
  const id = useId()
  return (
    <Accordion disableGutters className={className} variant="outlined"
      slotProps={{transition: {mountOnEnter}}} sx={{'&::before': {display: 'none'}}}>
      <AccordionSummary id={`${id}-summary`} aria-controls={`${id}-content`} expandIcon={<ExpandMoreRoundedIcon />}>
        {label}
      </AccordionSummary>
      <AccordionDetails>{children}</AccordionDetails>
    </Accordion>
  )
}
