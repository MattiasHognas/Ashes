// expect: 5 f|k1|k2|/k1|k2|/1000
// The generic forwarder asked for a whole list of records, beside a used declining thunk.
import Ashes.Collection.List.append as appendList
type Entry =
    | name: Str
    | parts: List(Str)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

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

Ashes.IO.print(Ashes.Text.fromInt(0
|> usedThunk
|> Ashes.Text.length) + " " + render(first) + "/" + render(second) + "/" + Ashes.Text.fromInt(burned))
