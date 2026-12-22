// expect: 42 1000 2v3v1 2v3v1 2v3v1
// A loop's let joins a retained part of its parameter with a fresh call result, and a closure capturing the let is kept past the loop and called after 1,000 further allocations, beside a used declining helper thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (n: Int) -> n + 1)(41)

let compute (temps: List(Int)) =
    Ashes.Collection.List.map(given (t) -> "v" + Ashes.Text.fromInt(t))(temps)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive build (drops: List(Int)) (temps: List(Int)) (known: Maybe(List(Str))) (fs: List(Int -> Str)) =
    match drops with
        | [] -> fs
        | slot :: rest ->
            let reaches =
                match known with
                    | Some(found) -> found
                    | None -> compute(slot :: temps)
            in
                let f =
                    given (u: Int) ->
                        Ashes.Collection.List.foldLeft(given (s) ->
                            given (n) -> s + n)(Ashes.Text.fromInt(u))(reaches)
                in build(rest)(temps)(Some(reaches))(f :: fs)

let fs = build([3, 4, 5])([1])(None)([])

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(usedThunk(0)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + Ashes.Collection.List.foldLeft(given (s) ->
    given (f) -> s + f(2) + " ")("")(fs))
