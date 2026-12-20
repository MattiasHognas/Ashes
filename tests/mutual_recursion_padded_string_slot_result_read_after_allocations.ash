// expect: ../q-longroot-t|1000
// The owned string in the wider member's slot is returned from the dispatch loop after the narrower
// member padded the slot on earlier iterations. The roots are a list made by a call and dropped
// right after the loop; the result is read after 1,000 further allocations.
let rel (root: Str) (path: Str) = "../" + path + "-" + root + "-t"

let recursive go (roots: List(Str)) (path: Str) =
    match roots with
        | [] -> None
        | root :: rest ->
            path
            |> rel(root)
            |> check(rest)(path)
and check (rest: List(Str)) (path: Str) (relative: Str) =
    if Ashes.Text.length(relative) > 10
    then Some(relative)
    else go(rest)(path)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let found =
    go(Ashes.Text.split("a,b,longroot,c")(","))("q")

let count = churn(1000)([])

match found with
    | Some(r) -> Ashes.IO.print(r + "|" + Ashes.Text.fromInt(count))
    | None -> Ashes.IO.print("none")
