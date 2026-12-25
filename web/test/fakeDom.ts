import { act } from 'react'

/**
 * Just enough of a document for react-dom to mount and update components in a test: elements, text, attributes. No
 * layout, no events. react-dom looks for the document as it loads: `mount` imports it once the document is there.
 */
class FakeNode {
  parentNode: FakeNode | null = null
  childNodes: FakeNode[] = []
  constructor(
    readonly nodeType: number,
    readonly nodeName: string,
    public nodeValue: string | null = null,
  ) {}
  get ownerDocument() {
    return fakeDocument
  }
  get firstChild() {
    return this.childNodes[0] ?? null
  }
  get lastChild() {
    return this.childNodes.at(-1) ?? null
  }
  get nextSibling(): FakeNode | null {
    const siblings = this.parentNode?.childNodes ?? []
    return siblings[siblings.indexOf(this) + 1] ?? null
  }
  get textContent(): string {
    return this.nodeType === 3 ? (this.nodeValue ?? '') : this.childNodes.map((child) => child.textContent).join('')
  }
  set textContent(value: string) {
    this.childNodes = value === '' ? [] : [new FakeNode(3, '#text', value)]
  }
  appendChild(child: FakeNode) {
    return this.insertBefore(child, null)
  }
  insertBefore(child: FakeNode, before: FakeNode | null) {
    child.parentNode?.removeChild(child)
    this.childNodes.splice(before ? this.childNodes.indexOf(before) : this.childNodes.length, 0, child)
    child.parentNode = this
    return child
  }
  removeChild(child: FakeNode) {
    this.childNodes.splice(this.childNodes.indexOf(child), 1)
    child.parentNode = null
    return child
  }
  addEventListener() {}
  removeEventListener() {}
}

export class FakeElement extends FakeNode {
  readonly namespaceURI = 'http://www.w3.org/1999/xhtml'
  readonly attributes = new Map<string, string>()
  readonly style: Record<string, unknown> = { setProperty() {} }
  constructor(name: string) {
    super(1, name.toUpperCase())
  }
  get tagName() {
    return this.nodeName
  }
  setAttribute(name: string, value: unknown) {
    this.attributes.set(name, String(value))
  }
  getAttribute(name: string) {
    return this.attributes.get(name) ?? null
  }
  removeAttribute(name: string) {
    this.attributes.delete(name)
  }
  /** The first element below this one with the attribute, at the value if one is given. */
  find(attribute: string, value?: string): FakeElement | null {
    for (const child of this.childNodes) {
      if (!(child instanceof FakeElement)) continue
      const own = child.getAttribute(attribute)
      const found = own !== null && (value === undefined || own === value) ? child : child.find(attribute, value)
      if (found) return found
    }
    return null
  }
}

const fakeDocument = Object.assign(new FakeNode(9, '#document'), {
  activeElement: null,
  createElement: (name: string) => new FakeElement(name),
  createElementNS: (_: string, name: string) => new FakeElement(name),
  createTextNode: (text: string) => new FakeNode(3, '#text', text),
})
const fakeWindow = { document: fakeDocument, HTMLIFrameElement: class {}, addEventListener() {}, removeEventListener() {} }
Object.assign(fakeDocument, { defaultView: fakeWindow, documentElement: new FakeElement('html') })

/** Mounts a component; `render` updates it in place. `unmount` also takes the document away again. */
export async function mount() {
  const globals = globalThis as Record<string, unknown>
  const before = { window: globals.window, document: globals.document, IS_REACT_ACT_ENVIRONMENT: undefined }
  Object.assign(globals, { IS_REACT_ACT_ENVIRONMENT: true, document: fakeDocument, window: fakeWindow })
  const { createRoot } = await import('react-dom/client')
  const container = new FakeElement('div')
  const root = createRoot(container as unknown as Element)
  return {
    container,
    render: (node: React.ReactNode) => act(() => root.render(node)),
    unmount: () => {
      act(() => root.unmount())
      for (const [name, value] of Object.entries(before)) {
        if (value === undefined) delete globals[name]
        else globals[name] = value
      }
    },
  }
}
