;; First core module: its own memory and the run export, so a later module without run must
;; not clear the entry.
(module
  (memory (export "memory") 1 1)
  (func (export "run")))
