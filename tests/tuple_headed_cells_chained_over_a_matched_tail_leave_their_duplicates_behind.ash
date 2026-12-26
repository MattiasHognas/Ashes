// expect: k7=k7|k7k=k7|k7=q|k7k=k7|m8=m8|m8k=m8|m8=q|m8k=m8|9000
// A non-tail recursion matches its own call's result and returns tuple-headed cells and the
// matched head chained over the matched tail (`(name, name) :: first :: (name, "q") :: first ::
// more`): each tuple's pattern-owner duplicates go to owned slots. Read after 1,000 further
// allocations.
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
                    match rest
                    |> aliases
                    |> keep(name) with
                        | [] -> [(name, name)]
                        | first :: more -> (name, name) :: first :: (name, "q") :: first :: more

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
