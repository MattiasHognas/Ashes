// expect: 5 y1,y1,y1,y1,x7 0 4 y2,y2,y2,x5 1 x7
// A loop whose successor is bound, through a let whose value is a match, out of a trait
// dictionary call's owned result releases the earlier iteration's result at the back edge.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type Pin =
    | Pin(Int, Str)

type Sem =
    | SemInt
    | SemList(Sem)
    deriving {Eq}

let shape formal actual (substitution: List(Pin)) =
    if formal == actual
    then Some(substitution)
    else None

let recursive walk (formals: List(Sem)) (arguments: List(Sem)) (row: Maybe(Int)) (substitution: List(Pin)) =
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
                                    | Some(r) -> shape(formal)(argument)(Pin(r)("y" + Ashes.Text.fromInt(r)) :: next)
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

let first = walk([SemInt, SemInt, SemInt, SemInt])([SemInt, SemInt, SemInt, SemInt])(Some(1))([Pin(7)("x" + Ashes.Text.fromInt(7))])

let second = walk([SemList(SemInt), SemInt, SemInt])([SemList(SemInt), SemInt, SemInt])(Some(2))([Pin(5)("x" + Ashes.Text.fromInt(5))])

let third = walk([SemInt])([SemInt])(None)([Pin(7)("x" + Ashes.Text.fromInt(7))])

let noise = churn(1000)([])

Ashes.IO.print(if Ashes.Text.byteLength(usedThunk(0)) == 5
then show(first) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise) - 1000) + " " + show(second) + " " + show(third)
else "bad")
