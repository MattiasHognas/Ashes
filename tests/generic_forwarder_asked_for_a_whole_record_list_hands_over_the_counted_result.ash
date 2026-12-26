// expect: f|k1|k2|/k1|k2|/1000
// A generic forwarder of a closure returning a list of records, asked for the result whole: it
// passes on its caller's word only, so the closure's owned result is what the caller adopts.
// Before, the forwarder's own arena request made the closure answer with an arena copy that the
// caller took as owned, and the next binding overwrote it.
import Ashes.Collection.List.append as appendList
type Entry =
    | name: Str
    | parts: List(Str)

let pick f (entries: List(Entry)) = f(entries)

let recursive mk n acc =
    if n == 0
    then acc
    else mk(n - 1)(Entry(name = "k" + Ashes.Text.fromInt(n), parts = ["p" + Ashes.Text.fromInt(n)]) :: acc)

let recursive render (entries: List(Entry)) =
    match entries with
        | [] -> ""
        | e :: rest -> e.name + "|" + render(rest)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let first =
    []
    |> mk(2)
    |> pick(given (extra) -> appendList([Entry(name = "f", parts = ["q"])])(extra))

let second =
    []
    |> mk(2)
    |> pick(given (extra) -> extra)

let burned =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(render(first) + "/" + render(second) + "/" + Ashes.Text.fromInt(burned))
