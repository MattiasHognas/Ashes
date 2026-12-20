// expect: ../../../4242qq-a-b-c;../../4242qq-a-b;../4242qq-a;4242qq;10004242qq
// A self-recursive loop hands a foreign call's fresh string to a string parameter that stays in
// the arena because it is consed into a list parameter: the slot releases nothing, so the string
// is copied into the arena and the counted one released. One call returns its own parameter, so
// the released reference is the one the call handed over; the list is read after 1,000 further
// allocations.
let rel (root: Str) (path: Str) = "../" + path + "-" + root

let keepS (s: Str) = s

let recursive f (which: Int) (roots: List(Str)) (path: Str) (kept: List(Str)) (relative: Str) =
    match which with
        | 0 ->
            match roots with
                | [] -> relative :: kept
                | root :: rest ->
                    path
                    |> keepS
                    |> f(1)(rest)(rel(root)(path))(kept)
        | _ ->
            if Ashes.Text.length(relative) > 3
            then
                path
                |> keepS
                |> f(0)(roots)(path)(relative :: kept)
            else
                relative
                |> rel("x")
                |> f(0)(roots)(path)(kept)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let base = Ashes.Text.fromInt(4242) + "qq"

let result = f(0)(["a", "b", "c"])(base)([])("")

let count = churn(1000)([])

Ashes.IO.print(Ashes.Collection.List.foldLeft(given (acc) ->
    given (x) -> acc + x + ";")("")(result) + Ashes.Text.fromInt(count) + base)
