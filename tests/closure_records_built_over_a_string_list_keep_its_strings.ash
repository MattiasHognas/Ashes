// A loop wraps each string of a list in a record with a closure field and the list is gone before
// the records are read. The records stay in the arena and keep the strings the caller passed, so
// each string reads back intact and nothing is left live.
// expect: n1 n2 n3 
type Region =
    | moduleName: Str
    | step: Int -> Int

let region (name: Str) =
    Region(moduleName = name, step = given (x: Int) -> x)

let recursive build (i: Int) (acc: List(Str)) =
    if i == 0
    then acc
    else build(i - 1)("n" + Ashes.Text.fromInt(i) :: acc)

let recursive wrap (names: List(Str)) (acc: List(Region)) =
    match names with
        | [] -> acc
        | n :: rest -> wrap(rest)(region(n) :: acc)

let recursive show (rs: List(Region)) (acc: Str) =
    match rs with
        | [] -> acc
        | r :: rest -> show(rest)(r.moduleName + " " + acc)

""
|> show(wrap(build(3)([]))([]))
|> Ashes.IO.print
