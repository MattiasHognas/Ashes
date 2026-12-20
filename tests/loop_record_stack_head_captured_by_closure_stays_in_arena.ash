// expect: n28
// A loop pops a record off a stack and hands on a closure that reads it (`given (_) -> first.name`),
// applied after the loop. The closure borrows the popped head, so a loop building a closure keeps
// the stack in the arena rather than releasing popped cells at the back edge. The helper's owned
// record result pushed onto that arena stack is copied into its cell and released at the push, so
// no counted cell is left alive at exit.
type Fact =
    | name: Str
    | value: Int

let fact (name: Str) (value: Int) = Fact(name = name, value = value)

let recursive fold (step: Int) (facts: List(Fact)) (shows: List(Int -> Str)) (last: Int -> Str) =
    if step >= 30
    then (shows, last)
    else
        match step % 3 with
            | 1 -> fold(step + 1)(fact("n" + Ashes.Text.fromInt(step))(step) :: facts)(shows)(last)
            | 2 ->
                match facts with
                    | [] -> fold(step + 1)(facts)(shows)(last)
                    | first :: rest ->
                        let show =
                            given (_) -> first.name
                        in fold(step + 1)(rest)(shows)(show)
            | _ -> fold(step + 1)(facts)(shows)(last)

match fold(0)([])([])(given (_) -> "none") with
    | (_, last) ->
        0
        |> last
        |> Ashes.IO.print
