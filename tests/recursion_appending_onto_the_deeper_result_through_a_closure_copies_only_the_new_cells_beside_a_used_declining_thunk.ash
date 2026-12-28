// expect: 5 p!=p|p=p|q!=q|q=q|/a!=a|a=a?|k1=v1|k2=v2|/20000
// The recursion appending onto the deeper result through a closure, beside a used declining thunk.
import Ashes.Collection.List.append as appendList
let pick f (entries: List((Str, Str))) = f(entries)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive aliases (names: List(Str)) =
    match names with
        | [] -> []
        | name :: rest ->
            if name == "skip"
            then aliases(rest)
            else
                let leafEntries = [(name + "!", name), (name, name)]
                in
                    rest
                    |> aliases
                    |> pick(given (extra) -> appendList(leafEntries)(extra))

let recursive names n acc =
    if n == 0
    then acc
    else names(n - 1)("m" + Ashes.Text.fromInt(n) :: acc)

let recursive mk n acc =
    if n == 0
    then acc
    else mk(n - 1)(("k" + Ashes.Text.fromInt(n), "v" + Ashes.Text.fromInt(n)) :: acc)

let recursive render entries =
    match entries with
        | [] -> ""
        | (a, b) :: rest -> a + "=" + b + "|" + render(rest)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let small = aliases(["p", "skip", "q"])

let onFresh =
    []
    |> mk(2)
    |> pick(given (extra) -> appendList([("a!", "a"), ("a", "a?")])(extra))

let big =
    []
    |> names(10000)
    |> aliases

let burned =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(Ashes.Text.fromInt(0
|> usedThunk
|> Ashes.Text.length) + " " + render(small) + "/" + render(onFresh) + "/" + Ashes.Text.fromInt(Ashes.Collection.List.length(big) + burned - 1000))
