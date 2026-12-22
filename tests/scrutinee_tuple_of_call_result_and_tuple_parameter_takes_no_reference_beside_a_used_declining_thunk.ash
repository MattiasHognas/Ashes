// expect: used! 1219
// The same helper beside a used declining helper, called once, its result printed first.
// A helper matches on a tuple literal of a call's result and its own tuple parameter, and every arm
// takes that tuple apart. The parameter is a counted tuple read from a counted list; the scrutinee
// tuple is no value of its own, so it takes no reference of the parameter, and every cell is
// released at exit.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type Shape =
    | Other
    | Grown
    | Fresh
    deriving {Eq, Show}

let shapeOf (argument: Int) (index: Int) =
    if argument == index
    then Grown
    else
        if argument > 100
        then Fresh
        else Other

let merge (beside: Maybe(Shape)) (local: Shape) =
    match beside with
        | None -> Some(local)
        | Some(Other) -> Some(local)
        | Some(shape) -> Some(shape)

let observeReset (argument: Int) (index: Int) (reset: (Bool, Maybe(Shape))) =
    match (shapeOf(argument)(index), reset) with
        | (local, (anyReset, beside)) ->
            if local != Grown && argument > 100
            then (true, beside)
            else (anyReset, merge(beside)(local))

let recursive observeResets (arguments: List(Int)) (index: Int) (resets: List((Bool, Maybe(Shape)))) =
    match (arguments, resets) with
        | (argument :: restArguments, reset :: restResets) -> observeReset(argument)(index)(reset) :: observeResets(restArguments)(index + 1)(restResets)
        | _ -> resets

let recursive initial (count: Int) =
    if count == 0
    then []
    else (false, None) :: initial(count - 1)

let recursive countResets (resets: List((Bool, Maybe(Shape)))) (total: Int) =
    match resets with
        | [] -> total
        | (true, _beside) :: rest -> countResets(rest)(total + 100)
        | (false, Some(Grown)) :: rest -> countResets(rest)(total + 10)
        | (false, _beside) :: rest -> countResets(rest)(total + 1)

let recursive run (n: Int) (total: Int) =
    if n == 0
    then total
    else
        run(n - 1)(total + countResets(4
        |> initial
        |> observeResets([0, 7, 3, 9])(0)
        |> observeResets([5, 1, 200, n])(0))(0))

0
|> run(10)
|> Ashes.Text.fromInt
|> (given (s) -> usedThunk(Unit) + " " + s)
|> Ashes.IO.print
