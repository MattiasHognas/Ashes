// expect: n28 n28!
// A loop pops strings off a stack placed on the reference-counted heap and hands on a closure that
// captures the popped head, directly or through a nested lambda matching on it, applied after the
// loop. The closure borrows the head, so a loop whose popped heads a closure captures keeps its
// stack in the arena instead of releasing each popped cell, and the head with it, at the back edge.

let recursive fold (step: Int) (facts: List(Str)) (last: Int -> Str) =
    if step >= 30
    then last
    else
        match step % 3 with
            | 1 -> fold(step + 1)("n" + Ashes.Text.fromInt(step) :: facts)(last)
            | 2 ->
                match facts with
                    | [] -> fold(step + 1)(facts)(last)
                    | first :: rest ->
                        let show =
                            given (_) -> first
                        in fold(step + 1)(rest)(show)
            | _ -> fold(step + 1)(facts)(last)

let recursive nested (step: Int) (facts: List(Str)) (last: Int -> Str) =
    if step >= 30
    then last
    else
        match step % 3 with
            | 1 -> nested(step + 1)("n" + Ashes.Text.fromInt(step) :: facts)(last)
            | 2 ->
                match facts with
                    | [] -> nested(step + 1)(facts)(last)
                    | first :: rest ->
                        nested(step + 1)(rest)(given (_) ->
                            ((given (mark) ->
                                match first with
                                    | "" -> mark
                                    | text -> text + mark))("!"))
            | _ -> nested(step + 1)(facts)(last)

Ashes.IO.print(fold(0)([])(given (_) -> "none")(0) + " " + nested(0)([])(given (_) -> "none")(0))
