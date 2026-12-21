// expect: ../../../qqqq-a-b-c|3|1003
// A merged group returns a tuple holding its string parameter beside scalars whose slot types are
// unresolved while the dispatch body is lowered, so the tuple stays in the arena; the string it
// stores is an arena copy, so no counted copy is left unreleased; it is read after 1,000 allocations.
let rel (root: Str) (path: Str) = "../" + path + "-" + root

let recursive go (roots: List(Str)) (path: Str) (steps: Int) =
    match roots with
        | [] -> (steps, path, Ashes.Text.fromInt(steps))
        | root :: rest ->
            check(rest)(rel(root)(path))(steps)
and check (rest: List(Str)) (path: Str) (steps: Int) = go(rest)(path)(steps + 1)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let result = go(["a", "b", "c"])("qqqq")(0)

let count = churn(1000)([])

match result with
    | (n, r, s) -> Ashes.IO.print(r + "|" + s + "|" + Ashes.Text.fromInt(n + count))
