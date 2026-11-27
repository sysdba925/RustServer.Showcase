import { render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { CSharpScriptFile } from './CSharpScriptFile'

describe('CSharpScriptFile', () => {
  it('shows a C# file glyph and a visual .cs suffix without changing the basename', () => {
    const { container } = render(<CSharpScriptFile scriptName="ActivityRewards" />)
    const filename = screen.getByLabelText('Script file: ActivityRewards.cs')
    expect(filename).toHaveAttribute('title', 'ActivityRewards.cs')
    expect(filename).toHaveTextContent('ActivityRewards.cs')
    expect(container.querySelector('svg text')).toHaveTextContent('C#')
  })
})
