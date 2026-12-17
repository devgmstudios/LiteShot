// YuNet face detection for Secure Screenshot's Windows app (LiteShot.Core/YuNetDetector.cs), on OpenCV 5's DNN engine,
// built from source with nothing that reports usage (no ONNX Runtime, OpenVINO, IPP or tracing). The C# side prepares
// each pass's input and decodes the faces; this only runs the network. Safe to call from several threads at once: an
// OpenCV network can't run on two threads at the same time, so each call borrows one from a pool.
//
// The C interface (the same as the tract version it replaces):
// - yunet_new(model, len): the engine for an ONNX model, or null (then yunet_last_error says why).
// - yunet_run(engine, planes, pw, ph, out, out_len): 0 when it ran, else 1 (bad arguments), 2 (OpenCV failed) or
//   3 (anything else). `planes` is 3 x ph x pw floats: the B, G and R planes, pw and ph multiples of 32. `out` gets,
//   for strides 8, 16 and 32 in turn, with n = (pw / stride) x (ph / stride): cls (n), obj (n), bbox (4n) and kps (10n)
//   floats, so 16 n per stride.
// - yunet_free(engine).
// - yunet_last_error(buf, cap): this thread's last error as UTF-8, up to cap bytes; returns its full length.

#include <opencv2/core.hpp>
#include <opencv2/dnn.hpp>
#include <cstdint>
#include <cstring>
#include <memory>
#include <mutex>
#include <string>
#include <vector>

namespace {

const int Strides[3] = {8, 16, 32};
const char* Kinds[4] = {"cls", "obj", "bbox", "kps"};
const int Widths[4] = {1, 1, 4, 10};

thread_local std::string last_error;

size_t output_len(size_t pw, size_t ph) {
    size_t n = 0;
    for (int s : Strides) n += (pw / s) * (ph / s) * 16;
    return n;
}

struct Engine {
    std::vector<char> model;
    std::vector<cv::String> names;  // cls_8, obj_8, bbox_8, kps_8, cls_16, ...
    std::mutex lock;
    std::vector<std::unique_ptr<cv::dnn::Net>> idle;

    std::unique_ptr<cv::dnn::Net> borrow() {
        {
            std::lock_guard<std::mutex> g(lock);
            if (!idle.empty()) {
                auto net = std::move(idle.back());
                idle.pop_back();
                return net;
            }
        }
        return std::make_unique<cv::dnn::Net>(cv::dnn::readNetFromONNX(model.data(), model.size()));
    }

    void give_back(std::unique_ptr<cv::dnn::Net> net) {
        std::lock_guard<std::mutex> g(lock);
        idle.push_back(std::move(net));
    }
};

}  // namespace

extern "C" {

__declspec(dllexport) Engine* yunet_new(const uint8_t* model, size_t len) {
    if (!model || len == 0) {
        last_error = "no model";
        return nullptr;
    }
    try {
        // Each pass runs on one core; the app runs several passes side by side.
        cv::setNumThreads(1);
        auto engine = std::make_unique<Engine>();
        engine->model.assign(reinterpret_cast<const char*>(model), reinterpret_cast<const char*>(model) + len);
        for (int s : Strides)
            for (const char* k : Kinds) engine->names.push_back(cv::format("%s_%d", k, s));
        engine->give_back(engine->borrow());  // reads the model once now, so a bad one fails here
        return engine.release();
    } catch (const cv::Exception& e) {
        last_error = e.what();
    } catch (const std::exception& e) {
        last_error = e.what();
    } catch (...) {
        last_error = "unknown error";
    }
    return nullptr;
}

__declspec(dllexport) int yunet_run(Engine* engine, const float* planes, size_t pw, size_t ph, float* out, size_t out_len) {
    if (!engine || !planes || !out || pw == 0 || ph == 0 || pw % 32 || ph % 32) {
        last_error = "bad arguments";
        return 1;
    }
    if (out_len != output_len(pw, ph)) {
        last_error = "the output needs " + std::to_string(output_len(pw, ph)) + " floats, not " + std::to_string(out_len);
        return 1;
    }
    try {
        auto net = engine->borrow();
        int shape[4] = {1, 3, (int)ph, (int)pw};
        cv::Mat input(4, shape, CV_32F, const_cast<float*>(planes));
        net->setInput(input);
        std::vector<cv::Mat> results;
        net->forward(results, engine->names);
        size_t at = 0;
        for (int k = 0; k < 3; k++) {
            size_t anchors = (pw / Strides[k]) * (ph / Strides[k]);
            for (int j = 0; j < 4; j++) {
                const cv::Mat& m = results[k * 4 + j];
                size_t n = m.total();
                if (n != anchors * Widths[j] || m.type() != CV_32F) {
                    last_error = cv::format("%s has %zu values, not %zu", engine->names[k * 4 + j].c_str(), n, anchors * Widths[j]);
                    engine->give_back(std::move(net));
                    return 2;
                }
                cv::Mat flat = m.isContinuous() ? m : m.clone();
                std::memcpy(out + at, flat.ptr<float>(), n * sizeof(float));
                at += n;
            }
        }
        engine->give_back(std::move(net));
        return 0;
    } catch (const cv::Exception& e) {
        last_error = e.what();
        return 2;
    } catch (const std::exception& e) {
        last_error = e.what();
        return 3;
    } catch (...) {
        last_error = "unknown error";
        return 3;
    }
}

__declspec(dllexport) void yunet_free(Engine* engine) { delete engine; }

__declspec(dllexport) size_t yunet_last_error(uint8_t* buf, size_t cap) {
    size_t n = last_error.size() < cap ? last_error.size() : cap;
    if (n > 0 && buf) std::memcpy(buf, last_error.data(), n);
    return last_error.size();
}

}  // extern "C"
