// The same function with its parameter annotated as a tuple generic in its first part: every
// round's cell reaches the result.
// expect: 6
external type Cell
external calloc(Int, Int) -> Cell

let reopen (round: Int) (state: (a, Bool)) =
    match state with
        | (_cells, false) -> state
        | (cells, true) ->
            let _ = calloc(1)(round)
            in (cells, false)

let step (round: Int) state =
    match state with
        | (cells, stopped) -> (calloc(1)(8) :: cells, round == 3 || round == 2)

let recursive steps (round: Int) state =
    if round == 0
    then state
    else
        state
        |> reopen(round)
        |> step(round)
        |> steps(round - 1)

match steps(6)(([], false)) with
    | (cells, stopped) ->
        cells
        |> Ashes.Collection.List.length
        |> Ashes.IO.print
