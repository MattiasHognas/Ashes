// expect: n e n
// Two mutually recursive loops: one leaves with `[]` beside a back edge, the other returns its
// accumulator through a scope copy that shares it. The exit releases the parameter rather than
// handing it over, since the returned value holds a reference of its own.
let recursive countDown =
    given (n: Int) ->
        if n <= 0
        then []
        else collect(n - 1)([n])
and collect =
    given (n: Int) ->
        given (acc: List(Int)) ->
            if n <= 0
            then acc
            else countDown(n - 1)

let describe (items: List(Int)) =
    match items with
        | [] -> "e"
        | _ :: _ -> "n"

Ashes.IO.print(describe(countDown(3)) + " " + describe(countDown(2)) + " " + describe(countDown(5)))
