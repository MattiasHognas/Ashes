// expect: abcabc
// A constrained function passed as a value (`foldLeft(concat)`) is a closure whose header does not
// say its function returns the result owned, yet the trait method it returns as it is builds its
// string on the reference-counted heap unless asked for an arena copy. The fold, which copies
// such a result as an arena value, asks for that copy, so no accumulator is left behind.
import Ashes.Collection.List as list
let concat a b = a + b

["a", "b", "c", "a", "b", "c"]
|> list.foldLeft(concat)("")
|> Ashes.IO.print
