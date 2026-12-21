// expect: used! a7=a7|a7=b|3000
// Beside a used generic thunk that declines the closure gate.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive pairs (names: List(Str)) =
    match names with
        | [] -> []
        | name :: rest ->
            if name == "skip"
            then pairs(rest)
            else [(name, name), (name + "", "b")]

let recursive render entries =
    match entries with
        | [] -> ""
        | (left, right) :: [] -> left + "=" + right
        | (left, right) :: rest -> left + "=" + right + "|" + render(rest)

let recursive churn n acc =
    if n == 0
    then acc
    else
        churn(n - 1)(acc + Ashes.Collection.List.length(pairs(["skip", "a" + Ashes.Text.fromInt(n)])))

let kept = pairs(["skip", "a" + Ashes.Text.fromInt(7)])

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let total = churn(1000)(0)

let burned =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(render(kept) + "|" + Ashes.Text.fromInt(total + burned))
