// expect: 175
// A loop pops records off a stack and hands on a closure that captures only an integer, not the
// popped head. The stack is placed on the reference-counted heap and its popped cells released at
// the back edge; only a closure that captures a head keeps the stack in the arena.
type Fact =
    | name: Str
    | value: Int

let fact (name: Str) (value: Int) = Fact(name = name, value = value)

let recursive fold (step: Int) (facts: List(Fact)) (total: Int) (last: Int -> Int) =
    if step >= 30
    then total + last(1)
    else
        match step % 3 with
            | 1 -> fold(step + 1)(fact("n" + Ashes.Text.fromInt(step))(step) :: facts)(total)(last)
            | 2 ->
                match facts with
                    | [] -> fold(step + 1)(facts)(total)(last)
                    | first :: rest ->
                        let weight = first.value
                        in
                            fold(step + 1)(rest)(total + weight)(given (x) -> x + step)
            | _ -> fold(step + 1)(facts)(total)(last)

(given (x) -> x)
|> fold(0)([])(0)
|> Ashes.IO.print
