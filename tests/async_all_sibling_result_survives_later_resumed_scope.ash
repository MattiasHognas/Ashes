// Two tasks under Ashes.Task.all share one arena. The one that suspended first resumes last, leaves a
// scope it entered before its await, and allocates: the finished sibling's result must still be intact.
// expect: 280008
let recursive total =
    given (xs) ->
        given (acc) ->
            match xs with
                | [] -> acc
                | x :: rest -> total(rest)(acc + x)

let task =
    async(match await Ashes.Task.all([async(let n =
        let _ = await Ashes.Task.sleep(60)
        in 0
    in total([7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7])(n)), async(let pair = (Ashes.Text.fromInt(4) + "1", [1, 2, 3])
    in
        let _ = await Ashes.Task.sleep(5)
        in
            match pair with
                | (s, a :: b :: c :: []) -> Ashes.Text.byteLength(s) + a + b + c
                | _ -> -100)]) with
        | Error(_) -> 0
        | Ok(results) ->
            match results with
                | a :: b :: [] -> a * 1000 + b
                | _ -> 0)

Ashes.IO.print(match Ashes.Task.run(task) with
    | Ok(n) -> n
    | Error(_) -> -1)
