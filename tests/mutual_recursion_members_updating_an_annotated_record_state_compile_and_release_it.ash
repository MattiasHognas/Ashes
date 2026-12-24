// expect: auuuu10|5|b:x>y>|3
// Each member updates its annotated record parameter and hands it to the other in tail position.
import Ashes.Collection.List
import Ashes.IO
import Ashes.Text
type State =
    | name: Str
    | count: Int
    | log: List(Str)

let recursive walk i (st: State) =
    if i > 3
    then st
    else step(i + 1)((st with name = st.name + "u"))
and step i (st: State) = walk(i)((st with count = st.count + i))

let recursive widen (st: State) =
    if st.count >= 5
    then st
    else narrow(st)("k" + Ashes.Text.fromInt(st.count))
and narrow (st: State) label = widen((st with count = st.count + 1, log = label :: st.log))

let recursive names (xs: List(Str)) (st: State) =
    match xs with
        | [] -> st
        | x :: rest -> note(x + ">")(rest)(st)
and note text (rest: List(Str)) (st: State) = names(rest)((st with name = st.name + text))

let recursive rounds n total =
    if n == 0
    then total
    else
        let walked = walk(0)(State(name = "r", count = n, log = [Ashes.Text.fromInt(n)]))
        in rounds(n - 1)(walked.count - n - 10 + total)

let first = walk(0)(State(name = "a", count = 0, log = []))

let second = widen(State(name = "a", count = 2, log = ["s"]))

let third = names(["x", "y"])(State(name = "b:", count = 0, log = []))

Ashes.IO.print(first.name + Ashes.Text.fromInt(first.count) + "|" + Ashes.Text.fromInt(second.count) + "|" + third.name + "|" + Ashes.Text.fromInt(rounds(200)(0) + 3))
