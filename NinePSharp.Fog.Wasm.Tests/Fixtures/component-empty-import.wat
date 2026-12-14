;; Second core module: imports from a module named only by the empty string.
(module
  (import "" "print" (func $print))
  (memory (export "memory") 1 1)
  (func (export "run") (call $print)))
