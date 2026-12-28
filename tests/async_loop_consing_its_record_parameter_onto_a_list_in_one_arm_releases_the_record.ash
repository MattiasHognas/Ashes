// expect: u612u612/r5xxxxxg1g2g3g4g512r5xxxg3g4g512/b8xxx!xxxx!xxxx!g2g2g3g5g5g6g8g8b8xxx!xxxx!g5g5g6g8g8/b1x!1
import Ashes.IO
import Ashes.Task
import Ashes.Text
let recursive texts (i: Int) acc =
    if i <= 0
    then acc
    else texts(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll (acc: Str) (xs: List(Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

type State =
    | names: List(Str)
    | label: Str
    | count: Int

let grown (s: State) (i: Int) = State(names = "g" + Ashes.Text.fromInt(i) :: s.names, label = s.label + "x", count = s.count + 1)

let exitOf (s: State) (kept: List(State)) =
    match kept with
        | [] -> s.label + joinAll("")(s.names)
        | k :: _ -> s.label + joinAll("")(s.names) + k.label + joinAll("")(k.names)

let unchanged (n: Int) =
    async(let recursive go (i: Int) (s: State) (kept: List(State)) =
        if i <= 0
        then exitOf(s)(kept)
        else
            match await Ashes.Task.all([async n]) with
                | Error(_) -> "error"
                | Ok(_) ->
                    if i % 2 == 0
                    then go(i - 1)(s)(s :: kept)
                    else go(i - 1)(s)(kept)
    in go(n)(State(names = texts(2)([]), label = "u" + Ashes.Text.fromInt(n), count = 0))([]))

let rebuilt (n: Int) =
    async(let recursive go (i: Int) (s: State) (kept: List(State)) =
        if i <= 0
        then exitOf(s)(kept)
        else
            match await Ashes.Task.all([async n]) with
                | Error(_) -> "error"
                | Ok(_) ->
                    if i % 2 == 0
                    then
                        go(i - 1)(grown(s)(i))(s :: kept)
                    else
                        go(i - 1)(grown(s)(i))(kept)
    in go(n)(State(names = texts(2)([]), label = "r" + Ashes.Text.fromInt(n), count = 0))([]))

let boundBefore (n: Int) =
    async((let recursive go (i: Int) (s: State) (kept: List(State)) =
        if i <= 0
        then exitOf(s)(kept)
        else
            let before = grown(s)(i)
            in
                match await Ashes.Task.all([async n]) with
                    | Error(_) -> "error"
                    | Ok(_) ->
                        if i % 3 == 0
                        then go(i - 1)(before)(s :: kept)
                        else
                            if i % 3 == 1
                            then go(i - 1)((s with label = before.label + "!"))(kept)
                            else
                                go(i - 1)(grown(before)(i))(kept)
    in go(n)(State(names = texts(n % 4)([]), label = "b" + Ashes.Text.fromInt(n), count = 0))([])))

let run task =
    match Ashes.Task.run(task) with
        | Ok(s) -> s
        | Error(_) -> "failed"

Ashes.IO.print(run(unchanged(6)) + "/" + run(rebuilt(5)) + "/" + run(boundBefore(8)) + "/" + run(boundBefore(1)))
