// expect: 5 1000
import Ashes.Collection.List.append as appendList
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive groups (names: List((Str, List(Str)))) (acc: List((Str, List(Str)))) =
    match names with
        | [] -> acc
        | (name, parts) :: rest ->
            if name == "skip"
            then groups(rest)(acc)
            else
                let entries = [(name, parts), (name + "!", parts)]
                in
                    match acc with
                        | [] -> groups(rest)(acc)
                        | (first, _) :: _ ->
                            acc
                            |> appendList(entries)
                            |> groups(rest)
                        | _ ->
                            match rest with
                                | [] -> groups(rest)(acc)
                                | _ -> groups(rest)(acc)

let recursive render entries =
    match entries with
        | [] -> ""
        | (alias, parts) :: rest -> alias + "=" + Ashes.Text.join(",")(parts) + "|" + render(rest)

let input (n: Int) = [("a" + Ashes.Text.fromInt(n), ["x" + Ashes.Text.fromInt(n), "y"]), ("skip", []), ("b", ["z" + Ashes.Text.fromInt(n)])]

let recursive churn n acc =
    if n == 0
    then acc
    else
        churn(n - 1)(acc + Ashes.Collection.List.length(groups(input(n))([])))

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let kept =
    groups(input(7))([])

let total = churn(1000)(0)

let burned =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(Ashes.Text.fromInt(0
|> usedThunk
|> Ashes.Text.length) + " " + render(kept) + Ashes.Text.fromInt(total + burned))
