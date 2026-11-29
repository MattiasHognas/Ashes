// expect: a!b!c!
// A constrained function value forwards its caller's request for an arena result to the trait
// method whose result it returns as it is: the string the method concatenates is then copied into
// the arena instead of being returned on the reference-counted heap to a caller that takes it as
// an arena value.
import Ashes.Collection.List as list
let exclaim s = s + "!"

let concat a b = a + b

["a", "b", "c"]
|> list.map(exclaim)
|> list.foldLeft(concat)("")
|> Ashes.IO.print
