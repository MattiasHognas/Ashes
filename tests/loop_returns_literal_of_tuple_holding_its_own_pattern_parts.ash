// expect: a7=a7|a7=b|3000
// A loop returns a list literal whose element is a tuple of a pattern part of its parameter. The
// tuple is part of the loop's arena result: it holds arena copies of the part, not retains nobody
// releases, and the kept result is read after further churn.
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
