// A function generic over the first part of its tuple parameter answers the parameter on one arm and
// a rebuilt tuple behind a foreign call on the other; a loop threads its state through it. The arm
// answering the parameter hands on the caller's tuple and leaves no counted copy of it behind.
// expect: 6
external type Cell
external calloc(Int, Int) -> Cell

let reopen (round: Int) state =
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
