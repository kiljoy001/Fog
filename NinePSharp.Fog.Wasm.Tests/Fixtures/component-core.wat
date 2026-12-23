;; A core module with one memory and no imports, valid inside a component.
(module
  (memory (export "memory") 1 1)
  (func (export "go")))
