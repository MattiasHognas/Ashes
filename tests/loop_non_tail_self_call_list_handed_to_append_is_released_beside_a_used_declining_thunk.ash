// expect: used! IO=Ashes.IO|Text=Ashes.Text|List=Ashes.Collection.List|3000
import Ashes.Collection.List.append as appendList
// A loop (a function with a tail self call) hands the list of its own non-tail self call to
// `append`, piped and nested. The call reads the callee's returns bit, so the counted list it gets
// back is released once append's result is copied; the kept result is read after further churn.
// Beside a used generic thunk that declines the closure gate.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

type Imp =
    | ModuleImport(Str, Int)
    | ValueImport(Str, Str)

let leafOf (name: Str) =
    match "."
    |> Ashes.Text.split(name)
    |> Ashes.Collection.List.reverse with
        | leaf :: _rest -> leaf
        | [] -> name

let recursive aliases imports =
    match imports with
        | [] -> []
        | ModuleImport(name, depth) :: rest ->
            let leafEntries =
                let leaf = leafOf(name)
                in
                    if leaf == name
                    then []
                    else [(leaf, name)]
            in
                if depth > 0
                then
                    rest
                    |> aliases
                    |> appendList(leafEntries)
                else
                    rest
                    |> aliases
                    |> appendList(leafEntries)
        | _ :: rest -> aliases(rest)

let recursive render entries =
    match entries with
        | [] -> ""
        | (alias, target) :: [] -> alias + "=" + target
        | (alias, target) :: rest -> alias + "=" + target + "|" + render(rest)

let importsOf (n: Int) = [ModuleImport("Ashes.IO")(0), ValueImport("M" + Ashes.Text.fromInt(n))("x"), ModuleImport("Ashes.Text")(1), ModuleImport("List")(0), ModuleImport("Ashes.Collection.List")(n)]

let recursive churn n acc =
    if n == 0
    then acc
    else
        churn(n - 1)(acc + Ashes.Collection.List.length(n
        |> importsOf
        |> aliases))

let kept =
    0
    |> importsOf
    |> aliases

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let total = churn(1000)(0)

let burned =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(render(kept) + "|" + Ashes.Text.fromInt(total + burned - 1000))
