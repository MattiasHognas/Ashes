// expect: used! 5 y1,y1,y1,y1,x7 0 4 y2,y2,y2,x5
// A loop matches the counted result of a call on its parameter (`match shape(formal)(argument)(substitution) with
// | Some(next) -> ...`), then binds a let to a match whose arms are `Some(next)` or a second call on `next`, and
// hands the let's part to its self call. Each iteration's result moves to the predecessor slot when the call
// runs again; the successor is a part of the newer result, so the back edge releases the older one. The
// results are read after 1,000 further allocations.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type Pin =
    | Pin(Int, Str)

let shape (formal: Int) (actual: Int) (substitution: List(Pin)) =
    if formal == actual
    then Some(substitution)
    else None

let recursive walk (formals: List(Int)) (arguments: List(Int)) (row: Maybe(Int)) (substitution: List(Pin)) =
    match arguments with
        | [] -> Some(substitution)
        | argument :: rest ->
            match formals with
                | formal :: restFormals ->
                    match shape(formal)(argument)(substitution) with
                        | None -> None
                        | Some(next) ->
                            let rowPinned =
                                match row with
                                    | None -> Some(next)
                                    | Some(r) -> shape(r)(r)(Pin(argument)("y" + Ashes.Text.fromInt(argument)) :: next)
                            in
                                match rowPinned with
                                    | None -> None
                                    | Some(withRow) -> walk(restFormals)(rest)(row)(withRow)
                | _ -> None

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive render pins =
    match pins with
        | [] -> ""
        | Pin(_n, s) :: [] -> s
        | Pin(_n, s) :: tail -> s + "," + render(tail)

let show result =
    match result with
        | Some(pins) ->
            Ashes.Text.fromInt(Ashes.Collection.List.length(pins)) + " " + render(pins)
        | None -> "none"

let first = walk([1, 1, 1, 1])([1, 1, 1, 1])(Some(1))([Pin(7)("x" + Ashes.Text.fromInt(7))])

let second = walk([2, 2, 2])([2, 2, 2])(Some(2))([Pin(5)("x" + Ashes.Text.fromInt(5))])

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(0) + " " + show(first) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise) - 1000) + " " + show(second))
