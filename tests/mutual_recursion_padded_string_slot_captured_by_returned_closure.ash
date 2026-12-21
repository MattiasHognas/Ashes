// expect: ../q-longroot!|../q-longroot?
// The owned string in the wider member's slot is captured by a closure the group returns, after the
// narrower member padded the slot on earlier iterations; the closure runs after 1,000 further
// allocations. The second group also defines an unused declining helper.
let rel (root: Str) (path: Str) = "../" + path + "-" + root

let recursive go (roots: List(Str)) (path: Str) =
    match roots with
        | [] -> None
        | root :: rest ->
            path
            |> rel(root)
            |> check(rest)(path)
and check (rest: List(Str)) (path: Str) (relative: Str) =
    if Ashes.Text.length(relative) > 8
    then
        Some(given (suffix) -> relative + suffix)
    else go(rest)(path)

let thunk f x =
    given (_u) -> f(x)

let recursive goThunk (roots: List(Str)) (path: Str) =
    match roots with
        | [] -> None
        | root :: rest ->
            path
            |> rel(root)
            |> checkThunk(rest)(path)
and checkThunk (rest: List(Str)) (path: Str) (relative: Str) =
    if Ashes.Text.length(relative) > 8
    then
        Some(given (suffix) -> relative + suffix)
    else goThunk(rest)(path)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let apply (found: Maybe(Str -> Str)) (suffix: Str) =
    match found with
        | Some(f) -> f(suffix)
        | None -> "none"

let first = go(["x", "longroot", "z"])("q")

let second = goThunk(["x", "longroot", "z"])("q")

let churned = churn(1000)([])

Ashes.IO.print(apply(first)("!") + "|" + apply(second)(if churned == 1000
then "?"
else "bad"))
