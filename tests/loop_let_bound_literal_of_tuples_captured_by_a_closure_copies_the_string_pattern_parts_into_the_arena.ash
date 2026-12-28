// expect: k7!=k7|k7=k7|m8!=m8|m8=m8|5000
// A `let`-bound literal of tuples a closure of the body captures copies the string pattern part
// `name` into the arena like an uncaptured literal: a closure leaving the window is copied with its
// environment. The kept list is read after 1,000 further allocations.
import Ashes.Collection.List.append as appendList
let pick f (entries: List((Str, Str))) = f(entries)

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

let recursive render entries =
    match entries with
        | [] -> ""
        | (alias, target) :: rest -> alias + "=" + target + "|" + render(rest)

let recursive churn n acc =
    if n == 0
    then acc
    else
        churn(n - 1)(acc + Ashes.Collection.List.length(aliases(["a" + Ashes.Text.fromInt(n), "skip", "b" + Ashes.Text.fromInt(n)])))

let kept = aliases(["k" + Ashes.Text.fromInt(7), "skip", "m" + Ashes.Text.fromInt(8)])

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let total = churn(1000)(0)

let burned =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(render(kept) + Ashes.Text.fromInt(total + burned))
