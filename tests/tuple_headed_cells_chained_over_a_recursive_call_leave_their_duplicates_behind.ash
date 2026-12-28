// expect: k7=k7|k7=z|k7k=k7|m8=m8|m8=z|m8k=m8|37009
// A non-tail recursion returns tuple-headed cells chained over its own call's result
// (`(name, name) :: (name, "z") :: keep(name)(aliases(rest))`): the result's normalizing copy
// holds references of its own, so each tuple's pattern-owner duplicates go to owned slots. Lists
// of 0, 1, 2 and 10,000 names; the result is read after 1,000 further allocations.
import Ashes.Collection.List.append as appendList
let keep (name: Str) (entries: List((Str, Str))) = (name + "k", name) :: entries

let recursive aliases (names: List(Str)) =
    match names with
        | [] -> []
        | name :: rest ->
            if name == "skip"
            then aliases(rest)
            else
                let leafEntries = [(name + "!", name)]
                in
                    (name, name) :: (name, "z") :: keep(name)(aliases(rest))

let recursive render entries =
    match entries with
        | [] -> ""
        | (alias, target) :: rest -> alias + "=" + target + "|" + render(rest)

let recursive churn n acc =
    if n == 0
    then acc
    else
        churn(n - 1)(acc + Ashes.Collection.List.length(aliases(["a" + Ashes.Text.fromInt(n), "skip", "b" + Ashes.Text.fromInt(n)])))

let recursive names n acc =
    if n == 0
    then acc
    else names(n - 1)("n" + Ashes.Text.fromInt(n) :: acc)

let sizes =
    Ashes.Collection.List.length([]
    |> names(0)
    |> aliases) + Ashes.Collection.List.length([]
    |> names(1)
    |> aliases) + Ashes.Collection.List.length([]
    |> names(2)
    |> aliases) + Ashes.Collection.List.length([]
    |> names(10000)
    |> aliases)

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

Ashes.IO.print(render(kept) + Ashes.Text.fromInt(total + burned + sizes))
