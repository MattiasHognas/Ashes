// expect: 1x1y
// A function whose match arms each return a partial application over a record the arm matched
// (`make(w)(name)`) joins the stages' closures. The joined closure is copied onto the
// reference-counted heap with references of its own, so the matched list is released behind it and
// the caller releases the closure after applying it.
type Where =
    | line: Int
    | column: Int

type Instr =
    | instruction: Int
    | location: Where
    | label: Str

let make (loc: Where) (name: Str) (k: Int) = Instr(instruction = k, location = loc, label = name)

let recursive wheres (n: Int) (acc: List(Where)) =
    if n == 0
    then acc
    else wheres(n - 1)(Where(line = n, column = n + 1) :: acc)

let stage (n: Int) (name: Str) =
    match wheres(n)([]) with
        | w :: _ -> make(w)(name)
        | [] -> make(Where(line = 0, column = 0))("empty")

let one = stage(5)("x")

let two = stage(7)("y")

match (one(1), two(2)) with
    | (Instr { location = w, label = s }, Instr { location = v, label = t }) -> Ashes.IO.print(Ashes.Text.fromInt(w.line) + s + Ashes.Text.fromInt(v.column - 1) + t)
