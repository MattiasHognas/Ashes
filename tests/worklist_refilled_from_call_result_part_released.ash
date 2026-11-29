// expect: 60
// A worklist walked by its consumed tail in one arm and refilled in the other from a part matched
// out of a call's result is placed on the reference-counted heap: the refill holds the reference
// the match retained for it, and the back edge releases the list each iteration replaces.
let recursive follow (definitions: List(Int)) (slots: List(Int)) (pending: List(Int)) =
    match definitions with
        | [] -> (slots, pending)
        | definition :: rest -> follow(rest)(definition :: slots)(pending)

let recursive walk (pending: List(Int)) (seen: Int) (slots: List(Int)) =
    match pending with
        | [] -> (slots, seen)
        | temp :: rest ->
            if temp < 0
            then walk(rest)(seen)(slots)
            else
                match follow([temp - 1, temp % 3])(slots)(rest) with
                    | (nextSlots, nextPending) -> walk(nextPending)(seen + 1)(nextSlots)

let recursive rounds (k: Int) (total: Int) =
    if k == 0
    then total
    else
        match walk([4, 9, -4])(0)([]) with
            | (slots, seen) -> rounds(k - 1)(total + Ashes.Collection.List.length(slots) + seen)

0
|> rounds(10)
|> Ashes.IO.print
