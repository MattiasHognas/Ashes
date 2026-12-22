// expect: b=z7|b!=z7|a7=x7,y|a7!=x7,y|5000
// A list literal a loop binds with a `let` holds arena tuples, each retaining the list pattern part
// `parts`. The literal's only reader is one call, whose result is normalized onto the
// reference-counted heap with references of its own; the tuples' retains are released after that
// call (6,006 cells were live at exit before). The kept list is read after 1,000 further allocations.
import Ashes.Collection.List.append as appendList
let recursive groups (names: List((Str, List(Str)))) (acc: List((Str, List(Str)))) =
    match names with
        | [] -> acc
        | (name, parts) :: rest ->
            if name == "skip"
            then groups(rest)(acc)
            else
                let entries = [(name, parts), (name + "!", parts)]
                in
                    acc
                    |> appendList(entries)
                    |> groups(rest)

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

Ashes.IO.print(render(kept) + Ashes.Text.fromInt(total + burned))
